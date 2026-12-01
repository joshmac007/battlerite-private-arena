# Data host - isolated per-ability drills

Generated 2026-11-30T20:53:44 by `dataserver/bin/DrillRunner.exe` (sources `dataserver/Drills/`, build `build_drills.ps1`). Machine-readable: `Data host - drills.json`; live plan: `Data host - live drill plan.json`.

Each scenario: one champion at a fixed open site facing +X, TutorialDummy targets that never act, a fresh `MatchSim`, expectations from retail constants (battlerites through `RiteLoadout.Effective`) and the measured rules in `specs/*.md`. `unknown` = no rule; only the observation is kept. Clock: 34 ms per tick (world clock), press on tick 5 after a 5-tick idle start. site -8,0; wall site -14,5 wall at +3.69. Dummy: TutorialDummy (1233344932), SpellCollisionRadius 0.6.

## Totals

| scenarios | pass | fail | unknown |
| ---: | ---: | ---: | ---: |
| 1500 | 1475 | 0 | 25 |

Wire validity: 216427/216427 snapshot entries decoded over 121919 snapshots (0 failed).

Checks by kind:

| check | pass | fail | unknown |
| --- | ---: | ---: | ---: |
| buff | 477 | 0 | 372 |
| cast.rejected | 84 | 0 | 0 |
| cast.release | 1390 | 0 | 26 |
| cast.started | 1474 | 0 | 26 |
| caster.displacement | 141 | 0 | 33 |
| damage | 642 | 0 | 315 |
| duration | 433 | 0 | 130 |
| energy.final | 667 | 0 | 432 |
| energy.release | 1390 | 0 | 26 |
| heal | 36 | 0 | 15 |
| hit | 702 | 0 | 397 |
| hit.tick | 475 | 0 | 0 |
| knockback | 143 | 0 | 112 |
| knockback.distance | 82 | 0 | 17 |
| remove | 884 | 0 | 37 |
| rite.trigger | 0 | 0 | 338 |
| shield | 4 | 0 | 4 |
| spawn.castObject | 1287 | 0 | 129 |
| wire.decode | 1500 | 0 | 0 |

## Per champion

| champion | kit script | scenarios | pass | fail | unknown |
| --- | --- | ---: | ---: | ---: | ---: |
| Alysia | DataHost.Kits.Alysia.dll | 51 | 51 | 0 | 0 |
| Ashka | DataHost.Kits.dll | 50 | 50 | 0 | 0 |
| Bakko | DataHost.Kits.Bakko.dll | 52 | 52 | 0 | 0 |
| Blossom | DataHost.Kits.Blossom.dll | 48 | 48 | 0 | 0 |
| Croak | DataHost.Kits.Croak.dll | 56 | 56 | 0 | 0 |
| Destiny | DataHost.Kits.Destiny.dll | 52 | 52 | 0 | 0 |
| Ezmo | DataHost.Kits.Ezmo.dll | 48 | 48 | 0 | 0 |
| Freya | DataHost.Kits.Freya.dll | 65 | 65 | 0 | 0 |
| Iva | DataHost.Kits.Iva.dll | 42 | 42 | 0 | 0 |
| Jade | DataHost.Kits.Jade.dll | 56 | 56 | 0 | 0 |
| Jamila | DataHost.Kits.Jamila.dll | 63 | 61 | 0 | 2 |
| Jumong | DataHost.Kits.Jumong.dll | 70 | 58 | 0 | 12 |
| Lucie | DataHost.Kits.Lucie.dll | 47 | 47 | 0 | 0 |
| Oldur | DataHost.Kits.Oldur.dll | 47 | 47 | 0 | 0 |
| Pearl | DataHost.Kits.Pearl.dll | 50 | 50 | 0 | 0 |
| Pestilus | DataHost.Kits.Pestilus.dll | 55 | 55 | 0 | 0 |
| Poloma | DataHost.Kits.Poloma.dll | 61 | 61 | 0 | 0 |
| Raigon | DataHost.Kits.Raigon.dll | 53 | 52 | 0 | 1 |
| Rook | DataHost.Kits.Rook.dll | 46 | 46 | 0 | 0 |
| Ruh Kaan | - | 61 | 61 | 0 | 0 |
| Shen Rao | - | 49 | 47 | 0 | 2 |
| Shifu | DataHost.Kits.Shifu.dll | 70 | 62 | 0 | 8 |
| Sirius | DataHost.Kits.Sirius.dll | 54 | 54 | 0 | 0 |
| Taya | DataHost.Kits.Taya.dll | 42 | 42 | 0 | 0 |
| Thorn | DataHost.Kits.Thorn.dll | 64 | 64 | 0 | 0 |
| Ulric | DataHost.Kits.Ulric.dll | 46 | 46 | 0 | 0 |
| Varesh | DataHost.Kits.Varesh.dll | 50 | 50 | 0 | 0 |
| Zander | DataHost.Kits.Zander.dll | 52 | 52 | 0 | 0 |

## Failed scenarios by first divergence (check | suggested owner)

| class | scenarios | examples |
| --- | ---: | --- |

## Failed checks by class (includes checks downstream of the first divergence)

| class | failed checks | example |
| --- | ---: | --- |

## Expectation corrections from replay evidence

Constants-only expectations that replays proved wrong were corrected in `Drills/Matrix.cs` (generic rules in the hit/cast model, per-object rules in `DrillMatrix.Correct`). Numbers still come from retail constants (object or rite); the evidence named in brackets is the replay source: library fixer (projectile walls, recast timing, chain presses, Varesh consume, Shifu per-hit knockback), kit fixer for the first 11 kits, newer-kits fixer for the other 17, and the `Data host - <Champion> kit gate.json` measured rules/findings.

Corrected expectations: 551 in 267 scenarios.

| evidence | corrected expectations |
| --- | ---: |
| newer-kits fixer (17 newer kits) | 220 |
| kit fixer (first 11 kits) | 190 |
| library fixer (projectile walls, recast timing, chain presses, Varesh, Shifu) | 96 |
| kit gate report measured rules | 35 |
| data | 10 |

<details><summary>Alysia (10 scenarios)</summary>

- `Alysia.SplinterAbility.base.EnemyCenter` buff:FrostDebuff@enemy: yes -> no [kit fixer, first 11 kits (replays); Alysia kit gate: Frost Bolt adds Frost only to an already chilled target]
- `Alysia.SplinterAbility.base.EnemyEdge` buff:FrostDebuff@enemy: yes -> no [kit fixer, first 11 kits (replays); Alysia kit gate: Frost Bolt adds Frost only to an already chilled target]
- `Alysia.SplinterSecondAbility.chain2.EnemyCenter` buff:FrostDebuff@enemy: yes -> no [kit fixer, first 11 kits (replays); Alysia kit gate: Frost Bolt adds Frost only to an already chilled target]
- `Alysia.SplinterSecondAbility.chain2.EnemyEdge` buff:FrostDebuff@enemy: yes -> no [kit fixer, first 11 kits (replays); Alysia kit gate: Frost Bolt adds Frost only to an already chilled target]
- `Alysia.IceLanceAbility.base.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Alysia.IceLanceAbility.base.EnemyBehindWall` hit.tick@enemy: t30+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Alysia.IceLanceAbility.prebuff:Frozen.EnemyCenter` buff:FrostDebuff@enemy: yes -> no [kit fixer, first 11 kits (replays); Alysia kit gate (v410, synced FrostFactor of 87 meters): Frozen blocks chill while live, a hit adds no Frost and spawns no meter]
- `Alysia.ColdSnapAbility.prebuff:Frozen.EnemyCenter` buff:FrostDebuff@enemy: yes -> no [kit fixer, first 11 kits (replays); Alysia kit gate (v410, synced FrostFactor of 87 meters): Frozen blocks chill while live, a hit adds no Frost and spawns no meter]
- `Alysia.FractalUpgrade.SplinterAbility.rite.EnemyCenter` buff:FrostDebuff@enemy: yes -> no [kit fixer, first 11 kits (replays); Alysia kit gate: Frost Bolt adds Frost only to an already chilled target]
- `Alysia.FrozenMuseUpgrade.SplinterAbility.rite.EnemyCenter` buff:FrostDebuff@enemy: yes -> no [kit fixer, first 11 kits (replays); Alysia kit gate: Frost Bolt adds Frost only to an already chilled target]
- `Alysia.FrozenMuseUpgrade.SplinterAbility.rite.EnemyCenter` damage@enemy: 19+-0.51 -> 15+-0.51 [Alysia kit gate: Frost Bolt bonus damage only on an already chilled target]
- `Alysia.LastMinuteAdjustmentUpgrade.LastMinuteAbility.rite-recast.Self` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]

</details>

<details><summary>Ashka (1 scenarios)</summary>

- `Ashka.InfernoUpgrade.VolcanoAbility.rite.EnemyCenter` damage@enemy: 20+-0.51 -> 30+-0.51 [kit fixer, first 11 kits (replays): rite constant InfernoDamage read by the script]

</details>

<details><summary>Bakko (8 scenarios)</summary>

- `Bakko.WarAxeAbility.base.EnemyCenter` buff:RampageBuff@caster: yes -> no [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeAbility.base.EnemyCenter` duration:RampageBuff@caster: 4+-0.011 -> dropped [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeAbility.base.EnemyCenter` buff:AdrenalineRushBuff@caster: yes -> no [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarAxeAbility.base.EnemyCenter` duration:AdrenalineRushBuff@caster: 4+-0.011 -> dropped [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarAxeAbility.base.EnemyEdge` buff:RampageBuff@caster: yes -> no [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeAbility.base.EnemyEdge` duration:RampageBuff@caster: 4+-0.011 -> dropped [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeAbility.base.EnemyEdge` buff:AdrenalineRushBuff@caster: yes -> no [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarAxeAbility.base.EnemyEdge` duration:AdrenalineRushBuff@caster: 4+-0.011 -> dropped [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarAxeAbility.rage.EnemyCenter` buff:RampageBuff@caster: unknown unknown -> unknown [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeAbility.rage.EnemyCenter` duration:RampageBuff@caster: unknown -> dropped [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeAbility.rage.EnemyCenter` buff:AdrenalineRushBuff@caster: unknown unknown -> unknown [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarAxeAbility.rage.EnemyCenter` duration:AdrenalineRushBuff@caster: unknown -> dropped [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarAxeSecondAbility.chain2.EnemyCenter` buff:RampageBuff@caster: yes -> no [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeSecondAbility.chain2.EnemyCenter` duration:RampageBuff@caster: 4+-0.011 -> dropped [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeSecondAbility.chain2.EnemyCenter` buff:AdrenalineRushBuff@caster: yes -> no [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarAxeSecondAbility.chain2.EnemyCenter` duration:AdrenalineRushBuff@caster: 4+-0.011 -> dropped [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarAxeSecondAbility.chain2.EnemyEdge` buff:RampageBuff@caster: yes -> no [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeSecondAbility.chain2.EnemyEdge` duration:RampageBuff@caster: 4+-0.011 -> dropped [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeSecondAbility.chain2.EnemyEdge` buff:AdrenalineRushBuff@caster: yes -> no [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarAxeSecondAbility.chain2.EnemyEdge` duration:AdrenalineRushBuff@caster: 4+-0.011 -> dropped [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarAxeSecondAbility.rage.EnemyCenter` buff:RampageBuff@caster: unknown unknown -> unknown [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeSecondAbility.rage.EnemyCenter` duration:RampageBuff@caster: unknown -> dropped [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.WarAxeSecondAbility.rage.EnemyCenter` buff:AdrenalineRushBuff@caster: unknown unknown -> unknown [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarAxeSecondAbility.rage.EnemyCenter` duration:AdrenalineRushBuff@caster: unknown -> dropped [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.WarShoutAbility.rage.EnemyCenter` hit@enemy: yes -> no [newer-kits fixer (replays): WarShout IgnoreEnemies True (data)]
- `Bakko.WarShoutAbility.rage.EnemyCenter` hit.tick@enemy: t9+-1 -> dropped [newer-kits fixer (replays): WarShout IgnoreEnemies True (data)]
- `Bakko.WarShoutAbility.rage.EnemyCenter` damage@enemy: unknown unknown -> 0+-0.51 [newer-kits fixer (replays): WarShout IgnoreEnemies True (data)]
- `Bakko.AxeAndShieldUpgrade.WarAxeAbility.rite.EnemyCenter` buff:RampageBuff@caster: yes -> no [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.AxeAndShieldUpgrade.WarAxeAbility.rite.EnemyCenter` duration:RampageBuff@caster: 4+-0.011 -> dropped [newer-kits fixer (replays): RampageBuff only from WarShout + Rampage]
- `Bakko.AxeAndShieldUpgrade.WarAxeAbility.rite.EnemyCenter` buff:AdrenalineRushBuff@caster: yes -> no [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]
- `Bakko.AxeAndShieldUpgrade.WarAxeAbility.rite.EnemyCenter` duration:AdrenalineRushBuff@caster: 4+-0.011 -> dropped [newer-kits fixer (replays): WarAxe consumes AdrenalineRushBuff (79/79), does not apply it]

</details>

<details><summary>Blossom (7 scenarios)</summary>

- `Blossom.ThwackAbility.uncharged.EnemyCenter` knockback@enemy: yes -> no [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]
- `Blossom.ThwackAbility.uncharged.EnemyCenter` knockback.distance@enemy: 0.5+-0.35 -> dropped [kit fixer, first 11 kits (replays)]
- `Blossom.ThwackAbility.uncharged.EnemyCenter` buff:Slow@enemy: yes -> no [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]
- `Blossom.ThwackAbility.uncharged.EnemyCenter` duration:Slow@enemy: 1.5+-0.011 -> dropped [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]
- `Blossom.ThwackAbility.uncharged.EnemyEdge` knockback@enemy: yes -> no [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]
- `Blossom.ThwackAbility.uncharged.EnemyEdge` knockback.distance@enemy: 0.5+-0.35 -> dropped [kit fixer, first 11 kits (replays)]
- `Blossom.ThwackAbility.uncharged.EnemyEdge` buff:Slow@enemy: yes -> no [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]
- `Blossom.ThwackAbility.uncharged.EnemyEdge` duration:Slow@enemy: 1.5+-0.011 -> dropped [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]
- `Blossom.BoomBloomAbility.base.EnemyOut` hit@enemy: no -> yes [newer-kits fixer (replays): range-end BoomBloom detonation (Radius 2.65) hits the EnemyOut target]
- `Blossom.BoomBloomAbility.base.EnemyOut` damage@enemy: 0+-0.51 -> unknown [newer-kits fixer (replays): range-end BoomBloom detonation (Radius 2.65) hits the EnemyOut target]
- `Blossom.BoomBloomAbility.base.EnemyOut` knockback@enemy: no -> unknown [newer-kits fixer (replays): range-end BoomBloom detonation (Radius 2.65) hits the EnemyOut target]
- `Blossom.BoomBloomAbility.base.EnemyOut` energy.final@caster: 0+-0.51 -> unknown [newer-kits fixer (replays): range-end BoomBloom detonation (Radius 2.65) hits the EnemyOut target]
- `Blossom.BoomBloomAbility.base.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Blossom.BoomBloomAbility.base.EnemyBehindWall` hit.tick@enemy: t29+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Blossom.BoomBloomAbility.base.EnemyBehindWall` knockback.distance@enemy: 1+-0.35 -> unknown [rig: behind-wall dummy pose overlaps map geometry (MapCollisionRadius 0.6), knockback starts with a push-out]
- `Blossom.HopAndSkipUpgrade.InstinctRecastAbility.rite-recast.Self` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Blossom.NaturesCycleUpgrade.ThwackAbility.rite.EnemyCenter` knockback@enemy: yes -> no [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]
- `Blossom.NaturesCycleUpgrade.ThwackAbility.rite.EnemyCenter` knockback.distance@enemy: 0.5+-0.35 -> dropped [kit fixer, first 11 kits (replays)]
- `Blossom.NaturesCycleUpgrade.ThwackAbility.rite.EnemyCenter` buff:Slow@enemy: yes -> no [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]
- `Blossom.NaturesCycleUpgrade.ThwackAbility.rite.EnemyCenter` duration:Slow@enemy: 1.5+-0.011 -> dropped [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]
- `Blossom.WeakeningPitchUpgrade.ThwackAbility.rite.EnemyCenter` knockback@enemy: yes -> no [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]
- `Blossom.WeakeningPitchUpgrade.ThwackAbility.rite.EnemyCenter` knockback.distance@enemy: 0.5+-0.35 -> dropped [kit fixer, first 11 kits (replays)]
- `Blossom.WeakeningPitchUpgrade.ThwackAbility.rite.EnemyCenter` buff:Slow@enemy: yes -> no [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]
- `Blossom.WeakeningPitchUpgrade.ThwackAbility.rite.EnemyCenter` duration:Slow@enemy: 1.5+-0.011 -> dropped [kit fixer, first 11 kits (replays): light Thwack no knockback/slow]

</details>

<details><summary>Croak (8 scenarios)</summary>

- `Croak.BladeStrikeChargedAbility.charged.EnemyCenter` buff:NewCamouflage@caster: yes -> no [newer-kits fixer (replays): NewCamouflage is a reference, not applied on hit]
- `Croak.BladeStrikeChargedAbility.charged.EnemyCenter` duration:NewCamouflage@caster: 2+-0.011 -> dropped [newer-kits fixer (replays): NewCamouflage is a reference, not applied on hit]
- `Croak.BladeStrikeChargedAbility.charged.EnemyCenter` buff:Stun@enemy: yes -> no [newer-kits fixer (replays) / Croak kit gate: Stun (BuffType, StunDuration) only when NewCamouflage is live at the release, 55/55 v409 Stun spawns; the drill caster is not stealthed (BladeStrikeCharged state HasStealth)]
- `Croak.BladeStrikeChargedAbility.charged.EnemyCenter` duration:Stun@enemy: 1+-0.011 -> dropped [newer-kits fixer (replays) / Croak kit gate: Stun (BuffType, StunDuration) only when NewCamouflage is live at the release, 55/55 v409 Stun spawns; the drill caster is not stealthed (BladeStrikeCharged state HasStealth)]
- `Croak.BladeStrikeChargedAbility.charged.EnemyEdge` buff:NewCamouflage@caster: yes -> no [newer-kits fixer (replays): NewCamouflage is a reference, not applied on hit]
- `Croak.BladeStrikeChargedAbility.charged.EnemyEdge` duration:NewCamouflage@caster: 2+-0.011 -> dropped [newer-kits fixer (replays): NewCamouflage is a reference, not applied on hit]
- `Croak.BladeStrikeChargedAbility.charged.EnemyEdge` buff:Stun@enemy: yes -> no [newer-kits fixer (replays) / Croak kit gate: Stun (BuffType, StunDuration) only when NewCamouflage is live at the release, 55/55 v409 Stun spawns; the drill caster is not stealthed (BladeStrikeCharged state HasStealth)]
- `Croak.BladeStrikeChargedAbility.charged.EnemyEdge` duration:Stun@enemy: 1+-0.011 -> dropped [newer-kits fixer (replays) / Croak kit gate: Stun (BuffType, StunDuration) only when NewCamouflage is live at the release, 55/55 v409 Stun spawns; the drill caster is not stealthed (BladeStrikeCharged state HasStealth)]
- `Croak.ToxinMuckAbility.base.Ally` hit@ally: yes -> no [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.ToxinMuckAbility.base.Ally` hit.tick@ally: t34+-1 -> dropped [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.ToxinMuckAbility.base.Ally` heal@ally: 6+-0.51 -> 0+-0.51 [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.ToxinMuckAbility.base.Ally` energy.final@caster: 5+-0.51 -> 0+-0.51 [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.FrogLeapRecastAbility.recast.Self` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Croak.FrogLeapRecastAbility.recast.EnemyNear` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Croak.LethalToxinsUpgrade.ToxinMuckAbility.rite.Ally` hit@ally: yes -> no [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.LethalToxinsUpgrade.ToxinMuckAbility.rite.Ally` hit.tick@ally: t34+-1 -> dropped [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.LethalToxinsUpgrade.ToxinMuckAbility.rite.Ally` heal@ally: 6+-0.51 -> 0+-0.51 [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.LethalToxinsUpgrade.ToxinMuckAbility.rite.Ally` energy.final@caster: 5+-0.51 -> 0+-0.51 [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.MendingToxinUpgrade.ToxinMuckAbility.rite.Ally` hit@ally: yes -> no [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.MendingToxinUpgrade.ToxinMuckAbility.rite.Ally` hit.tick@ally: t34+-1 -> dropped [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.MendingToxinUpgrade.ToxinMuckAbility.rite.Ally` heal@ally: 6+-0.51 -> 0+-0.51 [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.MendingToxinUpgrade.ToxinMuckAbility.rite.Ally` energy.final@caster: 5+-0.51 -> 0+-0.51 [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.SpitSpitSpitUpgrade.ToxinMuckAbility.rite.Ally` hit@ally: yes -> no [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.SpitSpitSpitUpgrade.ToxinMuckAbility.rite.Ally` hit.tick@ally: t34+-1 -> dropped [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.SpitSpitSpitUpgrade.ToxinMuckAbility.rite.Ally` heal@ally: 6+-0.51 -> 0+-0.51 [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]
- `Croak.SpitSpitSpitUpgrade.ToxinMuckAbility.rite.Ally` energy.final@caster: 5+-0.51 -> 0+-0.51 [newer-kits fixer (replays): ToxinMuck heals Croak per enemy hit, never allies]

</details>

<details><summary>Destiny (12 scenarios)</summary>

- `Destiny.ChargedBoltAbility.base.EnemyCenter` damage@enemy: 8+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Destiny.ChargedBoltAbility.base.EnemyEdge` damage@enemy: 8+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Destiny.ChargedBoltAbility.base.EnemyOut` damage@enemy: 0+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Destiny.ChargedBoltAbility.base.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.2)
- `Destiny.ChargedBoltAbility.base.EnemyBehindWall` hit.tick@enemy: t44+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.2)
- `Destiny.ChargedBoltAbility.base.EnemyBehindWall` damage@enemy: 8+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Destiny.MegaSphereAbility.base.EnemyCenter` hit@enemy: yes -> no [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyCenter` hit.tick@enemy: t49+-1 -> dropped [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyCenter` knockback.distance@enemy: 2+-0.35 -> dropped [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyCenter` duration:GradualSlow@enemy: 1+-0.011 -> dropped [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyCenter` damage@enemy: 14+-0.51 -> 0+-0.51 [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyCenter` knockback@enemy: yes -> no [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyCenter` buff:GradualSlow@enemy: yes -> no [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyCenter` remove:MegaSphereProjectile: t49+-1 -> dropped [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyEdge` remove:MegaSphereProjectile: t107+-1 -> dropped [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyEdge` knockback.distance@enemy: 2+-0.35 -> 1.5+-0.35 [Destiny kit gate: explosion knockback 1.5 m measured twice (no constant)]
- `Destiny.MegaSphereAbility.base.EnemyOut` hit@enemy: no -> yes [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyOut` damage@enemy: 0+-0.51 -> unknown [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyOut` knockback@enemy: no -> unknown [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyOut` buff:GradualSlow@enemy: no -> unknown [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyOut` energy.final@caster: 0+-0.51 -> unknown [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyOut` remove:MegaSphereProjectile: t108+-1 -> dropped [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyOut` damage@enemy: unknown unknown -> 14+-0.51 [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.MegaSphereAbility.base.EnemyOut` knockback@enemy: unknown unknown -> yes [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.PinballAbility.ultimate.EnemyNear` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Destiny.PinballAbility.prebuff:FlyingStun.EnemyNear` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Destiny.ExpansionPackUpgrade.MegaSphereAbility.rite.EnemyCenter` hit@enemy: yes -> no [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.ExpansionPackUpgrade.MegaSphereAbility.rite.EnemyCenter` hit.tick@enemy: t49+-1 -> dropped [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.ExpansionPackUpgrade.MegaSphereAbility.rite.EnemyCenter` knockback.distance@enemy: 2+-0.35 -> dropped [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.ExpansionPackUpgrade.MegaSphereAbility.rite.EnemyCenter` duration:GradualSlow@enemy: 1+-0.011 -> dropped [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.ExpansionPackUpgrade.MegaSphereAbility.rite.EnemyCenter` damage@enemy: 14+-0.51 -> 0+-0.51 [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.ExpansionPackUpgrade.MegaSphereAbility.rite.EnemyCenter` knockback@enemy: yes -> no [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.ExpansionPackUpgrade.MegaSphereAbility.rite.EnemyCenter` buff:GradualSlow@enemy: yes -> no [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.ExpansionPackUpgrade.MegaSphereAbility.rite.EnemyCenter` remove:MegaSphereProjectile: t49+-1 -> dropped [kit fixer, first 11 kits (replays) / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius 2.75); newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Destiny.PowerAttachmentUpgrade.ChargedBoltAbility.rite.EnemyCenter` damage@enemy: 8+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Destiny.PowerAttachmentUpgrade.ChargedBoltAbility.rite.EnemyCenter` damage@enemy: 8+-0.51 -> 9+-0.51 [Destiny kit gate: rite MinDamage adds to lerp(MinDamage, MaxDamage, 0) (ChargedBolt 9 with Power Attachment)]
- `Destiny.SilencingBlastUpgrade.ChargedBoltAbility.rite.EnemyCenter` damage@enemy: 8+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]

</details>

<details><summary>Ezmo (10 scenarios)</summary>

- `Ezmo.ChaosGripAbility.base.EnemyCenter` damage@enemy: 12+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Ezmo.ChaosGripAbility.base.EnemyEdge` damage@enemy: 12+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Ezmo.ChaosGripAbility.base.EnemyOut` damage@enemy: 0+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Ezmo.ChaosGripAbility.base.EnemyBehindWall` damage@enemy: 0+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Ezmo.DisplaceRecastAbility.recast.Self` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Ezmo.DisplaceRecastAbility.recast.EnemyNear` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Ezmo.CollapseUpgrade.ChaosGripAbility.rite.EnemyCenter` damage@enemy: 16+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Ezmo.DisruptionUpgrade.ChaosGripAbility.rite.EnemyCenter` damage@enemy: 12+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Ezmo.KeepAwayUpgrade.ChaosGripAbility.rite.EnemyCenter` damage@enemy: 12+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Ezmo.WarlocksGripUpgrade.ChaosGripWarlockAbility.rite-replace.EnemyCenter` damage@enemy: 12+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]

</details>

<details><summary>Freya (3 scenarios)</summary>

- `Freya.DischargeUpgrade.BashComboAbility.rite.EnemyCenter` damage@enemy: 16+-0.51 -> 10+-0.51 [data-only: DischargeUpgrade BonusDamage is read on the IsFinalComboStrike link (BashComboThird) vs a Static target (BashCombo StaticBuff/HadStaticBuff), like the replay-measured ThunderBolt BonusDamage vs Static]
- `Freya.SurgeUpgrade.ChargedStrikeAbility.rite.EnemyCenter` energy.final@caster: 0+-0.51 -> 25+-0.51 [data-only: SurgeUpgrade.SurgeEnergyReturn 25 refunded when Charged Strike hits (its 25 EnergyCost)]
- `Freya.ThunderBoltUpgrade.StormMaceAbility.rite.EnemyCenter` damage@enemy: 24+-0.51 -> 12+-0.51 [kit fixer, first 11 kits (replays): ThunderBolt BonusDamage only vs Static]

</details>

<details><summary>Iva (9 scenarios)</summary>

- `Iva.FlameThrowerAbility.EX.ex.EnemyNear` buff:OilDebuff@enemy: unknown [consumed, not applied: kit fixer / newer-kits fixer]
- `Iva.RocketLauncherAbility.base.EnemyCenter` buff:BurningOilDebuff@enemy: yes -> no [newer-kits fixer (replays): BurningOil only ignites oiled targets]
- `Iva.RocketLauncherAbility.base.EnemyCenter` duration:BurningOilDebuff@enemy: 3+-0.011 -> dropped [newer-kits fixer (replays): BurningOil only ignites oiled targets]
- `Iva.RocketLauncherAbility.base.EnemyEdge` buff:BurningOilDebuff@enemy: yes -> no [newer-kits fixer (replays): BurningOil only ignites oiled targets]
- `Iva.RocketLauncherAbility.base.EnemyEdge` duration:BurningOilDebuff@enemy: 3+-0.011 -> dropped [newer-kits fixer (replays): BurningOil only ignites oiled targets]
- `Iva.RocketLauncherAbility.base.EnemyOut` hit@enemy: no -> yes [newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Iva.RocketLauncherAbility.base.EnemyOut` damage@enemy: 0+-0.51 -> unknown [newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Iva.RocketLauncherAbility.base.EnemyOut` knockback@enemy: no -> unknown [newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Iva.RocketLauncherAbility.base.EnemyOut` buff:BurningOilDebuff@enemy: no -> unknown [newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Iva.RocketLauncherAbility.base.EnemyOut` energy.final@caster: 0+-0.51 -> unknown [newer-kits fixer (replays): range-end explosion hits the EnemyOut target]
- `Iva.ConcussionShotAbility.EX.ex.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Iva.ConcussionShotAbility.EX.ex.EnemyBehindWall` hit.tick@enemy: t23+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Iva.BoomUpgrade.RocketLauncherAbility.rite.EnemyCenter` buff:BurningOilDebuff@enemy: yes -> no [newer-kits fixer (replays): BurningOil only ignites oiled targets]
- `Iva.BoomUpgrade.RocketLauncherAbility.rite.EnemyCenter` duration:BurningOilDebuff@enemy: 3+-0.011 -> dropped [newer-kits fixer (replays): BurningOil only ignites oiled targets]
- `Iva.HeavyRocketUpgrade.RocketLauncherAbility.rite.EnemyCenter` buff:BurningOilDebuff@enemy: yes -> no [newer-kits fixer (replays): BurningOil only ignites oiled targets]
- `Iva.HeavyRocketUpgrade.RocketLauncherAbility.rite.EnemyCenter` duration:BurningOilDebuff@enemy: 3+-0.011 -> dropped [newer-kits fixer (replays): BurningOil only ignites oiled targets]
- `Iva.StockpileNewUpgrade.RocketLauncherAbility.rite.EnemyCenter` buff:BurningOilDebuff@enemy: yes -> no [newer-kits fixer (replays): BurningOil only ignites oiled targets]
- `Iva.StockpileNewUpgrade.RocketLauncherAbility.rite.EnemyCenter` duration:BurningOilDebuff@enemy: 3+-0.011 -> dropped [newer-kits fixer (replays): BurningOil only ignites oiled targets]
- `Iva.UTurnUpgrade.JetPackUTurnAbility.rite-recast.Self` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]

</details>

<details><summary>Jade (3 scenarios)</summary>

- `Jade.DisablingShotAbility.base.EnemyBehindWall` hit@enemy: unknown [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Jade.DeadlyFocusUpgrade.SnipeAbility.rite.EnemyCenter` damage@enemy: 38+-0.51 -> 43+-0.51 [newer-kits fixer (replays): rite constant DeadlyFocusBonusDamage]
- `Jade.SurpriseShotUpgrade.SnipeAbility.rite.EnemyCenter` duration:Stun@enemy: 0.5+-0.011 -> 0.8+-0.011 [newer-kits fixer (replays): SurpriseShot adds BaseBonusDuration (0.3 s) to Snipe's base StunDuration (0.5 s)]

</details>

<details><summary>Jamila (21 scenarios)</summary>

- `Jamila.AssassinsCutFourthAbility.chain4.EnemyCenter` cast.started: yes [evidence: library fixer, AssassinsCutFourth needs 4 presses]
- `Jamila.AssassinsCutFourthAbility.chain4.EnemyEdge` cast.started: yes [evidence: library fixer, AssassinsCutFourth needs 4 presses]
- `Jamila.AssassinsCutFourthAbility.chain4.EnemyOut` cast.started: yes [evidence: library fixer, AssassinsCutFourth needs 4 presses]
- `Jamila.ShadowStarAbility.base.EnemyCenter` damage@enemy: 20+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jamila.ShadowStarAbility.base.EnemyEdge` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jamila.ShadowStarAbility.base.EnemyOut` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jamila.BloodKunaiAbility.EX.ex.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Jamila.BloodKunaiAbility.EX.ex.EnemyBehindWall` hit.tick@enemy: t17+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Jamila.ElusiveStrikeChargedAbility.base.EnemyNear` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jamila.HookShotAbility.base.EnemyCenter` energy.final@caster: 3+-0.51 -> 6+-0.51 [Jamila kit gate (v409): HookShotProjectile spawns HookShotDash which strikes again at dash end (EnergyGain 3 + 3; damage check scores HookShotProjectile alone)]
- `Jamila.HookShotAbility.base.EnemyEdge` energy.final@caster: 3+-0.51 -> 6+-0.51 [Jamila kit gate (v409): HookShotProjectile spawns HookShotDash which strikes again at dash end (EnergyGain 3 + 3; damage check scores HookShotProjectile alone)]
- `Jamila.BurdeningWoundsUpgrade.ShadowStarAbility.rite.EnemyCenter` damage@enemy: 20+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jamila.BurdeningWoundsUpgrade.ShadowStarAbility.rite.EnemyCenter` duration:Slow@enemy: 1.5+-0.011 -> 3.5+-0.011 [newer-kits fixer (replays): rite constant BurdeningWounds BonusDuration]
- `Jamila.DeadlyStarUpgrade.ShadowStarAbility.rite.EnemyCenter` damage@enemy: 20+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jamila.DeadlyStarUpgrade.ShadowStarAbility.rite.EnemyCenter` damage@enemy: 20+-0.51 -> unknown [newer-kits fixer (replays): ShadowStar damage comes from DamageList; DeadlyStar BonusDamage vs DeadlyStarDamageList not settled]
- `Jamila.DeceptiveMomentumUpgrade.HookShotAbility.rite.EnemyCenter` energy.final@caster: 3+-0.51 -> 6+-0.51 [Jamila kit gate (v409): HookShotProjectile spawns HookShotDash which strikes again at dash end (EnergyGain 3 + 3; damage check scores HookShotProjectile alone)]
- `Jamila.FiringMechanismUpgrade.HookShotExtendedAbility.rite-replace.EnemyCenter` energy.final@caster: 3+-0.51 -> 6+-0.51 [Jamila kit gate (v409): HookShotProjectile spawns HookShotDash which strikes again at dash end (EnergyGain 3 + 3; damage check scores HookShotProjectile alone)]
- `Jamila.GoingForTheThroatUpgrade.DeadlyBlowAbility.rite.EnemyCenter` damage@enemy: 26+-0.51 -> 20+-0.51 [newer-kits fixer (replays): GoingForTheThroat adds stun time, not damage]
- `Jamila.GoingForTheThroatUpgrade.DeadlyBlowAbility.rite.EnemyCenter` duration:Stun@enemy: 0.25+-0.011 -> 0.6+-0.011 [newer-kits fixer (replays): GoingForTheThroat adds BonusDuration to the stun]
- `Jamila.MomentumStrikeUpgrade.HookShotAbility.rite.EnemyCenter` energy.final@caster: 3+-0.51 -> 6+-0.51 [Jamila kit gate (v409): HookShotProjectile spawns HookShotDash which strikes again at dash end (EnergyGain 3 + 3; damage check scores HookShotProjectile alone)]
- `Jamila.PowerHookUpgrade.HookShotAbility.rite.EnemyCenter` damage@enemy: 8+-0.51 -> unknown [newer-kits fixer (replays): PowerHook damage is distance-scaled]
- `Jamila.PowerHookUpgrade.HookShotAbility.rite.EnemyCenter` energy.final@caster: 3+-0.51 -> 6+-0.51 [Jamila kit gate (v409): HookShotProjectile spawns HookShotDash which strikes again at dash end (EnergyGain 3 + 3; damage check scores HookShotProjectile alone)]
- `Jamila.QuickStrikeUpgrade.QuickStrikeAbility.rite-recast.Self` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Jamila.QuickStrikeUpgradeOld.QuickStrikeAbility.rite-recast.Self` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jamila.ShadowDoubleUpgrade.ShadowDoubleAbility.rite-recast.EnemyCenter` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jamila.TasteOfBloodUpgrade.ShadowStarAbility.rite.EnemyCenter` damage@enemy: 20+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]

</details>

<details><summary>Jumong (35 scenarios)</summary>

- `Jumong.HuntingArrowAbility.base.EnemyCenter` buff:SeekersMarkBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.HuntingArrowAbility.base.EnemyEdge` buff:SeekersMarkBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.HuntingArrowAbility.base.EnemyOut` buff:SeekersMarkBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.HuntingArrowAbility.base.EnemyBehindWall` buff:SeekersMarkBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.HuntingArrowAbility.rage.EnemyCenter` buff:SeekersMarkBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.SeekersArrowAbility.EX.ex.EnemyCenter` buff:SeekersMarkBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.SeekersArrowAbility.EX.ex.EnemyEdge` buff:SeekersMarkBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.SeekersArrowAbility.EX.ex.EnemyOut` buff:SeekersMarkBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.SeekersArrowAbility.EX.ex.EnemyBehindWall` buff:SeekersMarkBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.SeekersArrowAbility.EX.rage.EnemyCenter` buff:SeekersMarkBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.SteadyShotRecastAbility.recast.EnemyCenter` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.SteadyShotRecastAbility.recast.EnemyCenter` buff:SeekersMarkBuff@enemy: unknown [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.SteadyShotRecastAbility.recast.EnemyEdge` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.SteadyShotRecastAbility.recast.EnemyEdge` buff:SeekersMarkBuff@enemy: unknown [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.SteadyShotRecastAbility.recast.EnemyOut` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.SteadyShotRecastAbility.recast.EnemyOut` buff:SeekersMarkBuff@enemy: unknown [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.SteadyShotRecastAbility.recast.EnemyBehindWall` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.SteadyShotRecastAbility.recast.EnemyBehindWall` hit@enemy: unknown [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Jumong.SteadyShotRecastAbility.recast.EnemyBehindWall` buff:SeekersMarkBuff@enemy: unknown [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.SteadyShotRecastAbility.rage.EnemyCenter` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.SteadyShotRecastAbility.rage.EnemyCenter` buff:SeekersMarkBuff@enemy: unknown [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.BlackArrowRecastAbility.recast.Self` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.BlackArrowRecastAbility.recast.EnemyNear` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.BlackArrowRecastAbility.rage.EnemyNear` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.RainOfArrowsRecastAbility.recast.EnemyCenter` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.RainOfArrowsRecastAbility.recast.EnemyEdge` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.RainOfArrowsRecastAbility.recast.EnemyOut` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.RainOfArrowsRecastAbility.rage.EnemyCenter` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Jumong.BearTrapAbility.base.EnemyCenter` energy.final@caster: 0+-0.51 -> 5+-0.51 [Jumong kit gate: BearTrap arms after ActivationTime 0.5 s, springs on the enemy dummy and grants EnergyGain 5]
- `Jumong.BearTrapAbility.base.EnemyEdge` energy.final@caster: 0+-0.51 -> 5+-0.51 [Jumong kit gate: BearTrap arms after ActivationTime 0.5 s, springs on the enemy dummy and grants EnergyGain 5]
- `Jumong.DragonSlayerAbility.ultimate.EnemyCenter` damage@enemy: 45+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jumong.DragonSlayerAbility.ultimate.EnemyCenter` buff:Stun@enemy: yes -> no [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DragonSlayerAbility.ultimate.EnemyCenter` duration:Stun@enemy: 1.2+-0.011 -> dropped [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DragonSlayerAbility.ultimate.EnemyEdge` damage@enemy: 45+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jumong.DragonSlayerAbility.ultimate.EnemyEdge` buff:Stun@enemy: yes -> no [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DragonSlayerAbility.ultimate.EnemyEdge` duration:Stun@enemy: 1.2+-0.011 -> dropped [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DragonSlayerAbility.ultimate.EnemyOut` damage@enemy: 45+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jumong.DragonSlayerAbility.ultimate.EnemyOut` buff:Stun@enemy: yes -> no [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DragonSlayerAbility.ultimate.EnemyOut` duration:Stun@enemy: 1.2+-0.011 -> dropped [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DragonSlayerAbility.ultimate.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Jumong.DragonSlayerAbility.ultimate.EnemyBehindWall` hit.tick@enemy: t68+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Jumong.DragonSlayerAbility.ultimate.EnemyBehindWall` damage@enemy: 45+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jumong.DragonSlayerAbility.ultimate.EnemyBehindWall` buff:Stun@enemy: yes -> no [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DragonSlayerAbility.ultimate.EnemyBehindWall` duration:Stun@enemy: 1.2+-0.011 -> dropped [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DragonSlayerAbility.rage.EnemyCenter` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jumong.DragonSlayerAbility.rage.EnemyCenter` buff:Stun@enemy: yes -> no [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DragonSlayerAbility.rage.EnemyCenter` duration:Stun@enemy: 1.2+-0.011 -> dropped [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DeadeyeUpgrade.DragonSlayerAbility.rite.EnemyCenter` damage@enemy: 45+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Jumong.DeadeyeUpgrade.DragonSlayerAbility.rite.EnemyCenter` damage@enemy: 45+-0.51 -> 50+-0.51 [Destiny kit gate: rite MinDamage adds to lerp(MinDamage, MaxDamage, 0) (ChargedBolt 9 with Power Attachment)]
- `Jumong.DeadeyeUpgrade.DragonSlayerAbility.rite.EnemyCenter` buff:Stun@enemy: yes -> no [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DeadeyeUpgrade.DragonSlayerAbility.rite.EnemyCenter` duration:Stun@enemy: 1.2+-0.011 -> dropped [newer-kits fixer (replays): DragonSlayer applies DragonSlayerStun, not BuffType2 Stun]
- `Jumong.DeadlyTrapUpgrade.BearTrapAbility.rite.EnemyCenter` energy.final@caster: 0+-0.51 -> 5+-0.51 [Jumong kit gate: BearTrap arms after ActivationTime 0.5 s, springs on the enemy dummy and grants EnergyGain 5]
- `Jumong.DeathMarkUpgrade.HuntingArrowAbility.rite-kitwide.EnemyCenter` buff:SeekersMarkBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Jumong.DisablingTrapUpgrade.BearTrapAbility.rite.EnemyCenter` energy.final@caster: 0+-0.51 -> 5+-0.51 [Jumong kit gate: BearTrap arms after ActivationTime 0.5 s, springs on the enemy dummy and grants EnergyGain 5]
- `Jumong.MarkedPreyUpgrade.BearTrapAbility.rite.EnemyCenter` energy.final@caster: 0+-0.51 -> 5+-0.51 [Jumong kit gate: BearTrap arms after ActivationTime 0.5 s, springs on the enemy dummy and grants EnergyGain 5]
- `Jumong.TrapperUpgrade.BearTrapAbility.rite.EnemyCenter` energy.final@caster: 0+-0.51 -> 5+-0.51 [Jumong kit gate: BearTrap arms after ActivationTime 0.5 s, springs on the enemy dummy and grants EnergyGain 5]

</details>

<details><summary>Lucie (8 scenarios)</summary>

- `Lucie.ToxicBoltAbility.base.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Lucie.ToxicBoltAbility.base.EnemyBehindWall` hit.tick@enemy: t22+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Lucie.PetrifyDartAbility.EX.ex.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Lucie.PetrifyDartAbility.EX.ex.EnemyBehindWall` hit.tick@enemy: t23+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Lucie.CripplingGooAbility.ultimate.EnemyCenter` damage@enemy: 18+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Lucie.CripplingGooAbility.ultimate.EnemyEdge` damage@enemy: 18+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Lucie.CripplingGooAbility.ultimate.EnemyOut` damage@enemy: 0+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Lucie.DeadlyBrewUpgrade.PanicFlaskAbility.rite.EnemyCenter` damage@enemy: 12+-0.51 -> 22+-0.51 [kit fixer, first 11 kits (replays): rite constant DeadlyBrew Damage read by the script]
- `Lucie.StickyGooUpgrade.CripplingGooAbility.rite.EnemyCenter` damage@enemy: 18+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Lucie.ToxicReaction.ClarityPotionAbility.rite.EnemyCenter` damage@enemy: 0+-0.51 -> 14+-0.51 [kit fixer, first 11 kits (replays): rite constants read by scripts (ToxicReaction Damage)]

</details>

<details><summary>Oldur (11 scenarios)</summary>

- `Oldur.ChronoBoltAbility.EX.ex.EnemyCenter` buff:SandsOfTimeBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Oldur.ChronoBoltAbility.EX.ex.EnemyEdge` buff:SandsOfTimeBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Oldur.ChronoBoltAbility.EX.ex.EnemyOut` buff:SandsOfTimeBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Oldur.ChronoBoltAbility.EX.ex.EnemyBehindWall` buff:SandsOfTimeBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Oldur.QuicksandAbility.base.EnemyCenter` buff:SandsOfTimeBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Oldur.QuicksandAbility.base.EnemyEdge` buff:SandsOfTimeBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Oldur.QuicksandAbility.base.EnemyOut` buff:SandsOfTimeBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Oldur.StoneGlassAbility.base.EnemyOut` hit@enemy: no -> yes [kit fixer, first 11 kits (replays) / Oldur kit gate: StoneGlass centred at owner + Direction x Offset 2, Radius 1.8]
- `Oldur.StoneGlassAbility.base.EnemyOut` damage@enemy: 0+-0.51 -> unknown [kit fixer, first 11 kits (replays) / Oldur kit gate: StoneGlass centred at owner + Direction x Offset 2, Radius 1.8]
- `Oldur.StoneGlassAbility.base.EnemyOut` knockback@enemy: no -> unknown [kit fixer, first 11 kits (replays) / Oldur kit gate: StoneGlass centred at owner + Direction x Offset 2, Radius 1.8]
- `Oldur.StoneGlassAbility.base.EnemyOut` buff:StoneGlassDebuff@enemy: no -> unknown [kit fixer, first 11 kits (replays) / Oldur kit gate: StoneGlass centred at owner + Direction x Offset 2, Radius 1.8]
- `Oldur.StoneGlassAbility.base.EnemyOut` energy.final@caster: 0+-0.51 -> unknown [kit fixer, first 11 kits (replays) / Oldur kit gate: StoneGlass centred at owner + Direction x Offset 2, Radius 1.8]
- `Oldur.EternalDunesUpgrade.QuicksandAbility.rite.EnemyCenter` buff:SandsOfTimeBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Oldur.SandStruckUpgrade.QuicksandRecastAbility.rite-recast.EnemyCenter` buff:SandsOfTimeBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Oldur.SandStruckUpgrade.QuicksandRecastAbility.rite-recast.EnemyCenter` damage@enemy: 18+-0.51 -> 9+-0.51 [Oldur kit gate (v409): SandStruck recast deals Damage x EffectivenessFactor 0.5 = 9 (QuicksandRecast\|damage 5/5)]
- `Oldur.SandTombUpgrade.QuicksandAbility.rite.EnemyCenter` buff:SandsOfTimeBuff@enemy: no [consumed, not applied: kit fixer / newer-kits fixer]
- `Oldur.SandTombUpgrade.QuicksandAbility.rite.EnemyCenter` buff:GradualSlow@enemy: yes -> no [kit fixer, first 11 kits (replays) / Oldur kit gate: SandTomb replaces the slow with Immobilize]
- `Oldur.SandTombUpgrade.QuicksandAbility.rite.EnemyCenter` duration:GradualSlow@enemy: 1+-0.011 -> dropped [kit fixer, first 11 kits (replays) / Oldur kit gate: SandTomb replaces the slow with Immobilize]

</details>

<details><summary>Pearl (2 scenarios)</summary>

- `Pearl.OceanTideUpgrade.DiveAbility.rite.Self` caster.displacement: 4.2+-0.35 -> 5.5+-0.35 [Pearl kit gate: OceanTide spawns OceanSageWaterBarrierArea at the Dive landing, pushing Pearl out by KnockbackRange 1.3 m]
- `Pearl.RipplingWatersUpgrade.VolatileWaterAbility.rite.EnemyCenter` damage@enemy: 18+-0.51 -> 15+-0.51 [newer-kits fixer (replays): RipplingWaters bonus needs a barrier crossing]

</details>

<details><summary>Pestilus (2 scenarios)</summary>

- `Pestilus.BrainBugAbility.EX.ex.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Pestilus.BrainBugAbility.EX.ex.EnemyBehindWall` hit.tick@enemy: t26+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Pestilus.SpiderlingVenomUpgrade.ArachnophobiaAbility.rite.EnemyCenter` damage@enemy: 0+-0.51 -> 8+-0.51 [Pestilus kit gate: venom Damage 8 per enemy (rite constant)]
- `Pestilus.SpiderlingVenomUpgrade.ArachnophobiaAbility.rite.EnemyCenter` duration:Panic@enemy: 1.5+-0.011 -> 2+-0.011 [Pestilus kit gate: Panic DebuffDuration 1.5 + SpiderlingVenom 0.5 = 2.0 recorded]

</details>

<details><summary>Poloma (16 scenarios)</summary>

- `Poloma.SoulTransferAbility.EX.ex.EnemyCenter` hit@enemy: yes -> no [kit fixer, first 11 kits (replays): SoulTransfer has no hit effect]
- `Poloma.SoulTransferAbility.EX.ex.EnemyCenter` hit.tick@enemy: t14+-1 -> dropped [kit fixer, first 11 kits (replays): SoulTransfer has no hit effect]
- `Poloma.SoulTransferAbility.EX.ex.EnemyEdge` hit@enemy: yes -> no [kit fixer, first 11 kits (replays): SoulTransfer has no hit effect]
- `Poloma.SoulTransferAbility.EX.ex.EnemyEdge` hit.tick@enemy: t20+-1 -> dropped [kit fixer, first 11 kits (replays): SoulTransfer has no hit effect]
- `Poloma.SoulTransferRecastAbility.recast.Self` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Poloma.SoulTransferRecastAbility.recast.EnemyNear` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Poloma.SoulTransferRecastAbility.recast.EnemyNear` hit@enemy: unknown unknown -> no [kit fixer, first 11 kits (replays): SoulTransfer has no hit effect]
- `Poloma.SoulTransferRecastAbility.recast.EnemyNear` damage@enemy: unknown unknown -> 0+-0.51 [kit fixer, first 11 kits (replays): SoulTransfer has no hit effect]
- `Poloma.SpiritRiftAbility.base.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays) / Poloma kit gate: Spirit Rift / Soul Drain affect enemies; Soul Drain heals Poloma once]
- `Poloma.SpiritRiftAbility.base.Ally` hit.tick@ally: t7+-1 -> dropped [kit fixer, first 11 kits (replays) / Poloma kit gate: Spirit Rift / Soul Drain affect enemies; Soul Drain heals Poloma once]
- `Poloma.SoulDrainAbility.EX.ex.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays) / Poloma kit gate: Spirit Rift / Soul Drain affect enemies; Soul Drain heals Poloma once]
- `Poloma.SoulDrainAbility.EX.ex.Ally` hit.tick@ally: t7+-1 -> dropped [kit fixer, first 11 kits (replays) / Poloma kit gate: Spirit Rift / Soul Drain affect enemies; Soul Drain heals Poloma once]
- `Poloma.SoulDrainAbility.EX.ex.Ally` heal@ally: 20+-0.51 -> 0+-0.51 [kit fixer, first 11 kits (replays) / Poloma kit gate: Spirit Rift / Soul Drain affect enemies; Soul Drain heals Poloma once]
- `Poloma.MalevolentSpiritAbility.base.EnemyCenter` damage@enemy: 20+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Poloma.MalevolentSpiritAbility.base.EnemyEdge` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Poloma.MalevolentSpiritAbility.base.EnemyOut` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Poloma.AffectionUpgrade.MalevolentSpiritAbility.rite.EnemyCenter` damage@enemy: 20+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Poloma.AffectionUpgrade.MalevolentSpiritAbility.rite.EnemyCenter` energy.final@caster: 5+-0.51 -> 10+-0.51 [Poloma kit gate (v410): AffectionReturn grants EnergyGain 5 on arrival (AffectionReturn\|energy 12/15)]
- `Poloma.DireWolfUpgrade.MalevolentSpiritAbility.rite.EnemyCenter` damage@enemy: 20+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Poloma.GhostlyStrikeUpgrade.SpiritGuideAbility.rite.EnemyCenter` knockback.distance@enemy: 2.25+-0.35 -> 3.6+-0.35 [kit fixer, first 11 kits (replays): GhostlyStrike knockback KnockbackRange x (1 + KnockbackBonus) = 2.25 x 1.6]
- `Poloma.SilverFangUpgrade.MalevolentSpiritAbility.rite.EnemyCenter` damage@enemy: 20+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Poloma.SoulEssenceUpgrade.SpiritRiftAbility.rite.EnemyCenter` buff:SpellPanic@enemy: yes -> no [kit fixer, first 11 kits (replays): SoulEssence applies SoulEssenceSpellPanic]
- `Poloma.SoulEssenceUpgrade.SpiritRiftAbility.rite.EnemyCenter` duration:SpellPanic@enemy: 0.5+-0.011 -> dropped [kit fixer, first 11 kits (replays): SoulEssence applies SoulEssenceSpellPanic]
- `Poloma.SoulEssenceUpgrade.SpiritRiftAbility.rite.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays) / Poloma kit gate: Spirit Rift / Soul Drain affect enemies; Soul Drain heals Poloma once]
- `Poloma.SoulEssenceUpgrade.SpiritRiftAbility.rite.Ally` hit.tick@ally: t7+-1 -> dropped [kit fixer, first 11 kits (replays) / Poloma kit gate: Spirit Rift / Soul Drain affect enemies; Soul Drain heals Poloma once]
- `Poloma.SpiritualWindUpgrade.SpiritRiftAbility.rite.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays) / Poloma kit gate: Spirit Rift / Soul Drain affect enemies; Soul Drain heals Poloma once]
- `Poloma.SpiritualWindUpgrade.SpiritRiftAbility.rite.Ally` hit.tick@ally: t7+-1 -> dropped [kit fixer, first 11 kits (replays) / Poloma kit gate: Spirit Rift / Soul Drain affect enemies; Soul Drain heals Poloma once]

</details>

<details><summary>Raigon (4 scenarios)</summary>

- `Raigon.SeismicShockAbility.base.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.2)
- `Raigon.SeismicShockAbility.base.EnemyBehindWall` hit.tick@enemy: t32+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.2)
- `Raigon.AerialStrikeUpgrade.AerialStrikeAbility.rite-recast.Self` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Raigon.DragonMasteryUpgrade.DragonPalmRecastAbility.rite-recast.Self` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Raigon.PerilousHeightUpgrade.SeismicShockAbility.rite.EnemyCenter` buff:SeismicShockDebuff@enemy: yes -> no [newer-kits fixer (replays): PerilousHeight replaces the debuff type]

</details>

<details><summary>Rook (7 scenarios)</summary>

- `Rook.BoulderTossAbility.base.EnemyCenter` buff:GradualSlow@enemy: yes -> no [newer-kits fixer (replays): GradualSlow only with Crag]
- `Rook.BoulderTossAbility.base.EnemyCenter` duration:GradualSlow@enemy: 1+-0.011 -> dropped [newer-kits fixer (replays): GradualSlow only with Crag]
- `Rook.BoulderTossAbility.base.EnemyEdge` buff:GradualSlow@enemy: yes -> no [newer-kits fixer (replays): GradualSlow only with Crag]
- `Rook.BoulderTossAbility.base.EnemyEdge` duration:GradualSlow@enemy: 1+-0.011 -> dropped [newer-kits fixer (replays): GradualSlow only with Crag]
- `Rook.SmackAbility.base.EnemyCenter` buff:BerserkBuff@caster: yes -> no [newer-kits fixer (replays): BerserkBuff from BerserkTrance (178/192), not Smack]
- `Rook.SmackAbility.base.EnemyCenter` duration:BerserkBuff@caster: 3+-0.011 -> dropped [newer-kits fixer (replays): BerserkBuff from BerserkTrance (178/192), not Smack]
- `Rook.SmackAbility.base.EnemyEdge` buff:BerserkBuff@caster: yes -> no [newer-kits fixer (replays): BerserkBuff from BerserkTrance (178/192), not Smack]
- `Rook.SmackAbility.base.EnemyEdge` duration:BerserkBuff@caster: 3+-0.011 -> dropped [newer-kits fixer (replays): BerserkBuff from BerserkTrance (178/192), not Smack]
- `Rook.SmackAbility.prebuff:Incapacitate.EnemyCenter` buff:BerserkBuff@caster: unknown unknown -> unknown [newer-kits fixer (replays): BerserkBuff from BerserkTrance (178/192), not Smack]
- `Rook.SmackAbility.prebuff:Incapacitate.EnemyCenter` duration:BerserkBuff@caster: unknown -> dropped [newer-kits fixer (replays): BerserkBuff from BerserkTrance (178/192), not Smack]
- `Rook.CragUpgrade.BoulderTossAbility.rite.EnemyCenter` duration:GradualSlow@enemy: 1+-0.011 -> 1.5+-0.011 [newer-kits fixer (replays): GradualSlow only with Crag; duration CragUpgrade.BuffDuration (data)]
- `Rook.CrumbleUpgrade.BoulderTossAbility.rite.EnemyCenter` buff:GradualSlow@enemy: yes -> no [newer-kits fixer (replays): GradualSlow only with Crag]
- `Rook.CrumbleUpgrade.BoulderTossAbility.rite.EnemyCenter` duration:GradualSlow@enemy: 1+-0.011 -> dropped [newer-kits fixer (replays): GradualSlow only with Crag]

</details>

<details><summary>Ruh Kaan (9 scenarios)</summary>

- `Ruh_Kaan.ClawOfTheWickedAbility.base.EnemyCenter` knockback.distance@enemy: 7+-0.35 -> 2.15+-0.35 [newer-kits fixer (replays): Claw is a pull to KnockbackMinDist (displacement = distance - KnockbackMinDist)]
- `Ruh_Kaan.ClawOfTheWickedAbility.base.EnemyEdge` knockback.distance@enemy: 7+-0.35 -> unknown [newer-kits fixer (replays): Claw is a pull to KnockbackMinDist; the end point for a contact near the range end / after a wall is not measured]
- `Ruh_Kaan.ClawOfTheWickedAbility.base.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Ruh_Kaan.ClawOfTheWickedAbility.base.EnemyBehindWall` hit.tick@enemy: t24+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Ruh_Kaan.ClawOfTheWickedAbility.base.EnemyBehindWall` knockback.distance@enemy: 7+-0.35 -> unknown [rig: behind-wall dummy pose overlaps map geometry (MapCollisionRadius 0.6), knockback starts with a push-out]
- `Ruh_Kaan.ClawOfTheUndyingAbility.EX.ex.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Ruh_Kaan.ClawOfTheUndyingAbility.EX.ex.EnemyBehindWall` hit.tick@enemy: t17+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Ruh_Kaan.AccumulateDarknessUpgrade.ShadowBoltAbility.rite.EnemyCenter` damage@enemy: 30.6+-0.51 -> unknown [newer-kits fixer (replays): AccumulateDarkness DamageModifier not applied by the kit (no replay evidence)]
- `Ruh_Kaan.AgonyUpgrade.ShadowBoltAbility.rite.EnemyCenter` damage@enemy: 30+-0.51 -> 36+-0.51 [newer-kits fixer (replays): Agony +AgonyBonusDamage every hit]
- `Ruh_Kaan.ColdEmbraceUpgrade.ClawOfTheWickedAbility.rite.EnemyCenter` knockback.distance@enemy: 7+-0.35 -> 2.15+-0.35 [newer-kits fixer (replays): Claw is a pull to KnockbackMinDist (displacement = distance - KnockbackMinDist)]
- `Ruh_Kaan.DeathGripUpgrade.ClawOfTheWickedAbility.rite.EnemyCenter` knockback.distance@enemy: 7+-0.35 -> 2.15+-0.35 [newer-kits fixer (replays): Claw is a pull to KnockbackMinDist (displacement = distance - KnockbackMinDist)]
- `Ruh_Kaan.TenaciousDemonUpgrade.ClawOfTheWickedAbility.rite.EnemyCenter` knockback.distance@enemy: 7+-0.35 -> 2.15+-0.35 [newer-kits fixer (replays): Claw is a pull to KnockbackMinDist (displacement = distance - KnockbackMinDist)]
- `Ruh_Kaan.TenaciousDemonUpgrade.ClawOfTheWickedAbility.rite.EnemyCenter` damage@enemy: 12+-0.51 -> 15+-0.51 [newer-kits fixer (replays): rite constant TenaciousDemon Drain]

</details>

<details><summary>Shen Rao (6 scenarios)</summary>

- `Shen_Rao.ShockBlastAbility.base.EnemyCenter` buff:FlamingPearlsBuff@enemy: yes -> no [newer-kits fixer (replays): FlamingPearlsBuff is the owner's pearl]
- `Shen_Rao.ShockBlastAbility.base.EnemyCenter` duration:FlamingPearlsBuff@enemy: 4.5+-0.011 -> dropped [newer-kits fixer (replays): FlamingPearlsBuff is the owner's pearl]
- `Shen_Rao.ShockBlastAbility.base.EnemyEdge` buff:FlamingPearlsBuff@enemy: yes -> no [newer-kits fixer (replays): FlamingPearlsBuff is the owner's pearl]
- `Shen_Rao.ShockBlastAbility.base.EnemyEdge` duration:FlamingPearlsBuff@enemy: 4.5+-0.011 -> dropped [newer-kits fixer (replays): FlamingPearlsBuff is the owner's pearl]
- `Shen_Rao.DragonForceUpgrade.ShockBlastAbility.rite.EnemyCenter` buff:FlamingPearlsBuff@enemy: yes -> no [newer-kits fixer (replays): FlamingPearlsBuff is the owner's pearl]
- `Shen_Rao.DragonForceUpgrade.ShockBlastAbility.rite.EnemyCenter` duration:FlamingPearlsBuff@enemy: 4.5+-0.011 -> dropped [newer-kits fixer (replays): FlamingPearlsBuff is the owner's pearl]
- `Shen_Rao.GrandArrivalUpgrade.GrandArrivalAbility.rite-recast.Self` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Shen_Rao.PuppeteerUpgrade.PuppeteerAbility.rite-recast.EnemyCenter` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Shen_Rao.RelocateUpgrade.RelocateAbility.rite-recast.Self` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]

</details>

<details><summary>Shifu (16 scenarios)</summary>

- `Shifu.SpearSlashAbility.base.EnemyCenter` buff:KunjuMeleeAttackBuff@caster: yes -> no [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashAbility.base.EnemyCenter` duration:KunjuMeleeAttackBuff@caster: 3+-0.011 -> dropped [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashAbility.base.EnemyCenter` buff:TempestRushBuff@caster: yes -> no [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashAbility.base.EnemyCenter` duration:TempestRushBuff@caster: 1.8+-0.011 -> dropped [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashAbility.base.EnemyCenter` knockback@enemy: yes -> no [newer-kits fixer (replays): slashes never knock back; library fixer (replays): SpearSlashSecond knockback is per hit, not summed]
- `Shifu.SpearSlashAbility.base.EnemyCenter` knockback.distance@enemy: 0.7+-0.35 -> dropped [newer-kits fixer (replays)]
- `Shifu.SpearSlashAbility.base.EnemyEdge` buff:KunjuMeleeAttackBuff@caster: yes -> no [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashAbility.base.EnemyEdge` duration:KunjuMeleeAttackBuff@caster: 3+-0.011 -> dropped [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashAbility.base.EnemyEdge` buff:TempestRushBuff@caster: yes -> no [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashAbility.base.EnemyEdge` duration:TempestRushBuff@caster: 1.8+-0.011 -> dropped [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashAbility.base.EnemyEdge` knockback@enemy: yes -> no [newer-kits fixer (replays): slashes never knock back; library fixer (replays): SpearSlashSecond knockback is per hit, not summed]
- `Shifu.SpearSlashAbility.base.EnemyEdge` knockback.distance@enemy: 0.7+-0.35 -> dropped [newer-kits fixer (replays)]
- `Shifu.SpearSlashAbility.rage.EnemyCenter` buff:KunjuMeleeAttackBuff@caster: unknown unknown -> unknown [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashAbility.rage.EnemyCenter` duration:KunjuMeleeAttackBuff@caster: unknown -> dropped [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashAbility.rage.EnemyCenter` buff:TempestRushBuff@caster: unknown unknown -> unknown [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashAbility.rage.EnemyCenter` duration:TempestRushBuff@caster: unknown -> dropped [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashAbility.rage.EnemyCenter` knockback@enemy: unknown unknown -> no [newer-kits fixer (replays): slashes never knock back; library fixer (replays): SpearSlashSecond knockback is per hit, not summed]
- `Shifu.SpearSlashAbility.rage.EnemyCenter` knockback.distance@enemy: unknown -> dropped [newer-kits fixer (replays)]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyCenter` buff:KunjuMeleeAttackBuff@caster: yes -> no [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyCenter` duration:KunjuMeleeAttackBuff@caster: 3+-0.011 -> dropped [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyCenter` buff:TempestRushBuff@caster: yes -> no [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyCenter` duration:TempestRushBuff@caster: 1.8+-0.011 -> dropped [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyCenter` knockback@enemy: yes -> no [newer-kits fixer (replays): slashes never knock back; library fixer (replays): SpearSlashSecond knockback is per hit, not summed]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyCenter` knockback.distance@enemy: 0.7+-0.35 -> dropped [newer-kits fixer (replays)]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyEdge` buff:KunjuMeleeAttackBuff@caster: yes -> no [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyEdge` duration:KunjuMeleeAttackBuff@caster: 3+-0.011 -> dropped [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyEdge` buff:TempestRushBuff@caster: yes -> no [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyEdge` duration:TempestRushBuff@caster: 1.8+-0.011 -> dropped [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyEdge` knockback@enemy: yes -> no [newer-kits fixer (replays): slashes never knock back; library fixer (replays): SpearSlashSecond knockback is per hit, not summed]
- `Shifu.SpearSlashSecondAbility.chain2.EnemyEdge` knockback.distance@enemy: 0.7+-0.35 -> dropped [newer-kits fixer (replays)]
- `Shifu.SpearSlashSecondAbility.rage.EnemyCenter` buff:KunjuMeleeAttackBuff@caster: unknown unknown -> unknown [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashSecondAbility.rage.EnemyCenter` duration:KunjuMeleeAttackBuff@caster: unknown -> dropped [newer-kits fixer (replays): KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash]
- `Shifu.SpearSlashSecondAbility.rage.EnemyCenter` buff:TempestRushBuff@caster: unknown unknown -> unknown [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashSecondAbility.rage.EnemyCenter` duration:TempestRushBuff@caster: unknown -> dropped [Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)]
- `Shifu.SpearSlashSecondAbility.rage.EnemyCenter` knockback@enemy: unknown unknown -> no [newer-kits fixer (replays): slashes never knock back; library fixer (replays): SpearSlashSecond knockback is per hit, not summed]
- `Shifu.SpearSlashSecondAbility.rage.EnemyCenter` knockback.distance@enemy: unknown -> dropped [newer-kits fixer (replays)]
- `Shifu.JavelinAbility.base.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Shifu.JavelinAbility.base.EnemyBehindWall` hit.tick@enemy: t17+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Shifu.SpearSlingerJavelinAbility.recast.EnemyCenter` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Shifu.SpearSlingerJavelinAbility.recast.EnemyEdge` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Shifu.SpearSlingerJavelinAbility.recast.EnemyOut` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Shifu.SpearSlingerJavelinAbility.recast.EnemyBehindWall` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Shifu.SpearSlingerJavelinAbility.recast.EnemyBehindWall` hit@enemy: unknown [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Shifu.SpearSlingerJavelinAbility.recast.Ally` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Shifu.SpearSlingerJavelinAbility.rage.EnemyCenter` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Shifu.SpearSlingerUpgrade.SpearSlingerJavelinAbility.rite-recast.EnemyCenter` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]
- `Shifu.SpearSlingerUpgrade.SpearSlingerJavelinAbility.rite-recast.Ally` cast.started: unknown [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Shifu.WhirlingBladeUpgrade.TendonSwingAbility.rite.EnemyCenter` energy.final@caster: 0+-0.51 -> 15+-0.51 [newer-kits fixer (replays): rite constant WhirlingBlade EnergyGain 15]

</details>

<details><summary>Sirius (11 scenarios)</summary>

- `Sirius.SunlightAbility.base.Ally` buff:SunbathBuff@ally: yes -> no [kit fixer, first 11 kits (replays): SunbathBuff is a rite state buff]
- `Sirius.SunlightAbility.base.Ally` duration:SunbathBuff@ally: 999+-0.011 -> dropped [kit fixer, first 11 kits (replays): SunbathBuff is a rite state buff]
- `Sirius.LunarStrikeAbility.base.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.LunarStrikeAbility.base.Ally` hit.tick@ally: t40+-1 -> dropped [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.LunarStrikeAbility.base.Ally` shield@ally: 20+-0.51 -> 0+-0.51 [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.LunarStrikeAbility.base.Ally` shield@ally: 0+-0.51 -> dropped [kit fixer, first 11 kits (replays)]
- `Sirius.DaybreakUpgrade.SunriseDaybreakAbility.rite-recast.Self` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]
- `Sirius.LunarChargeUpgrade.LunarStrikeAbility.rite.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.LunarChargeUpgrade.LunarStrikeAbility.rite.Ally` hit.tick@ally: t40+-1 -> dropped [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.LunarChargeUpgrade.LunarStrikeAbility.rite.Ally` shield@ally: 20+-0.51 -> 0+-0.51 [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.LunarChargeUpgrade.LunarStrikeAbility.rite.Ally` shield@ally: 0+-0.51 -> dropped [kit fixer, first 11 kits (replays)]
- `Sirius.LunaticUpgrade.LesserLunarStrikeAbility.rite-recast.EnemyCenter` duration:LunarStrikePetrify@enemy: 2.2+-0.011 -> dropped [Sirius kit gate: targets already petrified by the same owner get nothing (MaxPerOwnerOnTarget 1); the prefix LunarStrike petrify holds]
- `Sirius.LunaticUpgrade.LesserLunarStrikeAbility.rite-recast.EnemyCenter` hit.tick@enemy: t55+-1 -> dropped [Sirius kit gate: the recast lands on the target the prefix LunarStrike already petrified (same landing point), which gets nothing (MaxPerOwnerOnTarget 1): no landing event to time]
- `Sirius.LunaticUpgrade.LesserLunarStrikeAbility.rite-recast.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.LunaticUpgrade.LesserLunarStrikeAbility.rite-recast.Ally` hit.tick@ally: t55+-1 -> dropped [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.LunaticUpgrade.LesserLunarStrikeAbility.rite-recast.Ally` shield@ally: 20+-0.51 -> 0+-0.51 [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.LunaticUpgrade.LesserLunarStrikeAbility.rite-recast.Ally` shield@ally: 0+-0.51 -> dropped [kit fixer, first 11 kits (replays)]
- `Sirius.MoonlightUpgrade.LunarStrikeAbility.rite.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.MoonlightUpgrade.LunarStrikeAbility.rite.Ally` hit.tick@ally: t40+-1 -> dropped [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.MoonlightUpgrade.LunarStrikeAbility.rite.Ally` shield@ally: 20+-0.51 -> 0+-0.51 [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.MoonlightUpgrade.LunarStrikeAbility.rite.Ally` shield@ally: 0+-0.51 -> dropped [kit fixer, first 11 kits (replays)]
- `Sirius.MoonStoneUpgrade.LunarStrikeAbility.rite.EnemyCenter` duration:LunarStrikePetrify@enemy: 3+-0.011 -> 3.5+-0.011 [kit fixer, first 11 kits (replays): rite constants read by scripts (MoonStone BonusDuration)]
- `Sirius.MoonStoneUpgrade.LunarStrikeAbility.rite.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.MoonStoneUpgrade.LunarStrikeAbility.rite.Ally` hit.tick@ally: t40+-1 -> dropped [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.MoonStoneUpgrade.LunarStrikeAbility.rite.Ally` shield@ally: 20+-0.51 -> 0+-0.51 [kit fixer, first 11 kits (replays) / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield]
- `Sirius.MoonStoneUpgrade.LunarStrikeAbility.rite.Ally` shield@ally: 0+-0.51 -> dropped [kit fixer, first 11 kits (replays)]
- `Sirius.RadianceUpgrade.SunlightAbility.rite.Ally` buff:SunbathBuff@ally: yes -> no [kit fixer, first 11 kits (replays): SunbathBuff is a rite state buff]
- `Sirius.RadianceUpgrade.SunlightAbility.rite.Ally` duration:SunbathBuff@ally: 999+-0.011 -> dropped [kit fixer, first 11 kits (replays): SunbathBuff is a rite state buff]
- `Sirius.SunBathUpgrade.SunlightAbility.rite.Ally` buff:SunbathBuff@ally: yes -> no [kit fixer, first 11 kits (replays): SunbathBuff is a rite state buff]
- `Sirius.SunBathUpgrade.SunlightAbility.rite.Ally` duration:SunbathBuff@ally: 999+-0.011 -> dropped [kit fixer, first 11 kits (replays): SunbathBuff is a rite state buff]

</details>

<details><summary>Taya (4 scenarios)</summary>

- `Taya.WindBombAbility.base.EnemyCenter` buff:GradualSlow@enemy: yes -> no [newer-kits fixer (replays): WindBomb puts no slow on the wire]
- `Taya.WindBombAbility.base.EnemyCenter` duration:GradualSlow@enemy: 1.5+-0.011 -> dropped [newer-kits fixer (replays): WindBomb puts no slow on the wire]
- `Taya.WindBombAbility.base.EnemyCenter` knockback.distance@enemy: 1+-0.35 -> 0+-0.35 [newer-kits fixer (replays): WindBomb pulls to its centre (0 m for a target at the centre; pull length off centre not measured)]
- `Taya.WindBombAbility.base.EnemyEdge` buff:GradualSlow@enemy: yes -> no [newer-kits fixer (replays): WindBomb puts no slow on the wire]
- `Taya.WindBombAbility.base.EnemyEdge` duration:GradualSlow@enemy: 1.5+-0.011 -> dropped [newer-kits fixer (replays): WindBomb puts no slow on the wire]
- `Taya.WindBombAbility.base.EnemyEdge` knockback.distance@enemy: 1+-0.35 -> unknown [newer-kits fixer (replays): WindBomb pulls to its centre (0 m for a target at the centre; pull length off centre not measured)]
- `Taya.VortexUpgrade.WindBombAbility.rite.EnemyCenter` buff:GradualSlow@enemy: yes -> no [newer-kits fixer (replays): WindBomb puts no slow on the wire]
- `Taya.VortexUpgrade.WindBombAbility.rite.EnemyCenter` duration:GradualSlow@enemy: 1.5+-0.011 -> dropped [newer-kits fixer (replays): WindBomb puts no slow on the wire]
- `Taya.VortexUpgrade.WindBombAbility.rite.EnemyCenter` knockback.distance@enemy: 1+-0.35 -> 0+-0.35 [newer-kits fixer (replays): WindBomb pulls to its centre (0 m for a target at the centre; pull length off centre not measured)]
- `Taya.WindStreamUpgrade.WindBombAbility.rite.EnemyCenter` buff:GradualSlow@enemy: yes -> no [newer-kits fixer (replays): WindBomb puts no slow on the wire]
- `Taya.WindStreamUpgrade.WindBombAbility.rite.EnemyCenter` duration:GradualSlow@enemy: 1.5+-0.011 -> dropped [newer-kits fixer (replays): WindBomb puts no slow on the wire]
- `Taya.WindStreamUpgrade.WindBombAbility.rite.EnemyCenter` knockback.distance@enemy: 1+-0.35 -> 0+-0.35 [newer-kits fixer (replays): WindBomb pulls to its centre (0 m for a target at the centre; pull length off centre not measured)]

</details>

<details><summary>Thorn (15 scenarios)</summary>

- `Thorn.RootClawAbility.base.EnemyCenter` damage@enemy: 13+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawAbility.base.EnemyCenter` knockback@enemy: no [evidence: kit fixer, Thorn RootClaw pulls only on grip]
- `Thorn.RootClawAbility.base.EnemyCenter` buff:RootClawControlBuff@enemy: yes -> no [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawAbility.base.EnemyCenter` duration:RootClawControlBuff@enemy: 0.25+-0.011 -> dropped [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawAbility.base.EnemyEdge` damage@enemy: 13+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawAbility.base.EnemyEdge` knockback@enemy: no [evidence: kit fixer, Thorn RootClaw pulls only on grip]
- `Thorn.RootClawAbility.base.EnemyEdge` buff:RootClawControlBuff@enemy: yes -> no [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawAbility.base.EnemyEdge` duration:RootClawControlBuff@enemy: 0.25+-0.011 -> dropped [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawAbility.base.EnemyOut` damage@enemy: 0+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawAbility.base.EnemyOut` knockback@enemy: no [evidence: kit fixer, Thorn RootClaw pulls only on grip]
- `Thorn.RootClawAbility.rage.EnemyCenter` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawAbility.rage.EnemyCenter` knockback@enemy: no [evidence: kit fixer, Thorn RootClaw pulls only on grip]
- `Thorn.RootClawAbility.rage.EnemyCenter` buff:RootClawControlBuff@enemy: yes -> no [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawAbility.rage.EnemyCenter` duration:RootClawControlBuff@enemy: 0.25+-0.011 -> dropped [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawSecondAbility.chain2.EnemyCenter` damage@enemy: 13+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawSecondAbility.chain2.EnemyCenter` knockback@enemy: no [evidence: kit fixer, Thorn RootClaw pulls only on grip]
- `Thorn.RootClawSecondAbility.chain2.EnemyCenter` buff:RootClawControlBuff@enemy: yes -> no [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawSecondAbility.chain2.EnemyCenter` duration:RootClawControlBuff@enemy: 0.25+-0.011 -> dropped [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawSecondAbility.chain2.EnemyEdge` damage@enemy: 13+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawSecondAbility.chain2.EnemyEdge` knockback@enemy: no [evidence: kit fixer, Thorn RootClaw pulls only on grip]
- `Thorn.RootClawSecondAbility.chain2.EnemyEdge` buff:RootClawControlBuff@enemy: yes -> no [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawSecondAbility.chain2.EnemyEdge` duration:RootClawControlBuff@enemy: 0.25+-0.011 -> dropped [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawSecondAbility.chain2.EnemyOut` damage@enemy: 0+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawSecondAbility.chain2.EnemyOut` knockback@enemy: no [evidence: kit fixer, Thorn RootClaw pulls only on grip]
- `Thorn.RootClawSecondAbility.rage.EnemyCenter` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawSecondAbility.rage.EnemyCenter` knockback@enemy: no [evidence: kit fixer, Thorn RootClaw pulls only on grip]
- `Thorn.RootClawSecondAbility.rage.EnemyCenter` buff:RootClawControlBuff@enemy: yes -> no [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawSecondAbility.rage.EnemyCenter` duration:RootClawControlBuff@enemy: 0.25+-0.011 -> dropped [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawThirdAbility.chain3.EnemyCenter` damage@enemy: 16+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawThirdAbility.chain3.EnemyCenter` buff:RootClawControlBuff@enemy: yes -> no [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawThirdAbility.chain3.EnemyCenter` duration:RootClawControlBuff@enemy: 0.25+-0.011 -> dropped [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawThirdAbility.chain3.EnemyEdge` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawThirdAbility.chain3.EnemyEdge` buff:RootClawControlBuff@enemy: unknown unknown -> unknown [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawThirdAbility.chain3.EnemyEdge` duration:RootClawControlBuff@enemy: unknown -> dropped [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawThirdAbility.chain3.EnemyOut` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawThirdAbility.rage.EnemyCenter` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RootClawThirdAbility.rage.EnemyCenter` buff:RootClawControlBuff@enemy: yes -> no [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RootClawThirdAbility.rage.EnemyCenter` duration:RootClawControlBuff@enemy: 0.25+-0.011 -> dropped [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.BranchOutUpgrade.RootClawExtendedAbility.rite-replace.EnemyCenter` damage@enemy: 13+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.BranchOutUpgrade.RootClawExtendedAbility.rite-replace.EnemyCenter` knockback@enemy: no [evidence: kit fixer, Thorn RootClaw pulls only on grip]
- `Thorn.BranchOutUpgrade.RootClawExtendedAbility.rite-replace.EnemyCenter` buff:RootClawControlBuff@enemy: yes -> no [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.BranchOutUpgrade.RootClawExtendedAbility.rite-replace.EnemyCenter` duration:RootClawControlBuff@enemy: 0.25+-0.011 -> dropped [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RegrowthUpgrade.RootClawAbility.rite.EnemyCenter` damage@enemy: 13+-0.51 [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Thorn.RegrowthUpgrade.RootClawAbility.rite.EnemyCenter` knockback@enemy: no [evidence: kit fixer, Thorn RootClaw pulls only on grip]
- `Thorn.RegrowthUpgrade.RootClawAbility.rite.EnemyCenter` buff:RootClawControlBuff@enemy: yes -> no [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.RegrowthUpgrade.RootClawAbility.rite.EnemyCenter` duration:RootClawControlBuff@enemy: 0.25+-0.011 -> dropped [kit fixer, first 11 kits (replays): RootClawControlBuff is an owner control buff]
- `Thorn.WhiplashUpgrade.WhiplashAbility.rite-recast.Self` cast.started: unknown [evidence: newer-kits fixer, recasts needing a prior hit need a target]

</details>

<details><summary>Ulric (6 scenarios)</summary>

- `Ulric.AegisOfValorAbility.ultimate.EnemyCenter` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Ulric.AegisOfValorAbility.ultimate.EnemyEdge` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Ulric.AegisOfValorAbility.ultimate.EnemyOut` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Ulric.AegisOfPowerUpgrade.AegisOfValorAbility.rite.EnemyCenter` damage@enemy: unknown [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]
- `Ulric.DevotionUpgrade.HolyLightAbility.rite.Ally` heal@ally: 17+-0.51 -> 14+-0.51 [newer-kits fixer (replays): Devotion needs Lightbringer]
- `Ulric.EnchantedWeaponUpgrade.HammerOfJusticeAbility.rite.EnemyCenter` damage@enemy: 13+-0.51 -> 10+-0.51 [newer-kits fixer (replays): EnchantedWeapon needs Lightbringer]

</details>

<details><summary>Varesh (13 scenarios)</summary>

- `Varesh.HandOfPunishmentAbility.EX.ex.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Varesh.HandOfPunishmentAbility.EX.ex.EnemyBehindWall` hit.tick@enemy: t24+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.1)
- `Varesh.ShatterAbility.base.EnemyCenter` buff:Silence@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.ShatterAbility.base.EnemyCenter` duration:Silence@enemy: 0.5+-0.011 -> dropped [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.ShatterAbility.base.EnemyCenter` buff:GradualSlow@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.ShatterAbility.base.EnemyEdge` buff:Silence@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.ShatterAbility.base.EnemyEdge` duration:Silence@enemy: 0.5+-0.011 -> dropped [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.ShatterAbility.base.EnemyEdge` buff:GradualSlow@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.ShatterAbility.prebuff:HandOfCorruptionBuff.EnemyCenter` buff:Silence@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.ShatterAbility.prebuff:HandOfCorruptionBuff.EnemyCenter` duration:Silence@enemy: 0.5+-0.011 -> dropped [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.ShatterAbility.prebuff:HandOfJudgementBuff.EnemyCenter` buff:GradualSlow@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.CrushAbility.EX.ex.EnemyCenter` buff:Silence@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.CrushAbility.EX.ex.EnemyCenter` duration:Silence@enemy: 0.5+-0.011 -> dropped [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.CrushAbility.EX.ex.EnemyCenter` buff:GradualSlow@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.CrushAbility.EX.ex.EnemyEdge` buff:Silence@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.CrushAbility.EX.ex.EnemyEdge` duration:Silence@enemy: 0.5+-0.011 -> dropped [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.CrushAbility.EX.ex.EnemyEdge` buff:GradualSlow@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.CrushAbility.EX.prebuff:HandOfCorruptionBuff.EnemyCenter` buff:Silence@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.CrushAbility.EX.prebuff:HandOfCorruptionBuff.EnemyCenter` duration:Silence@enemy: 0.5+-0.011 -> dropped [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.CrushAbility.EX.prebuff:HandOfJudgementBuff.EnemyCenter` buff:GradualSlow@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.FractureUpgrade.ShatterAbility.rite.EnemyCenter` buff:Silence@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.FractureUpgrade.ShatterAbility.rite.EnemyCenter` duration:Silence@enemy: 0.5+-0.011 -> dropped [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.FractureUpgrade.ShatterAbility.rite.EnemyCenter` buff:GradualSlow@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.InhibitorUpgrade.InihibitorShatterAbility.rite-replace.EnemyCenter` buff:Silence@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.InhibitorUpgrade.InihibitorShatterAbility.rite-replace.EnemyCenter` duration:Silence@enemy: 0.5+-0.011 -> dropped [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.InhibitorUpgrade.InihibitorShatterAbility.rite-replace.EnemyCenter` buff:GradualSlow@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.LawBenderUpgrade.ShatterAbility.rite.EnemyCenter` buff:Silence@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.LawBenderUpgrade.ShatterAbility.rite.EnemyCenter` duration:Silence@enemy: 0.5+-0.011 -> dropped [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.LawBenderUpgrade.ShatterAbility.rite.EnemyCenter` buff:GradualSlow@enemy: yes -> no [library fixer (replays): Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow]
- `Varesh.ReturnUpgrade.WujuReformRecastAbility.rite-recast.Self` cast.started: yes [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]

</details>

<details><summary>Zander (10 scenarios)</summary>

- `Zander.GrandConjurationAbility.base.EnemyBehindWall` hit@enemy: yes [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.2)
- `Zander.GrandConjurationAbility.base.EnemyBehindWall` hit.tick@enemy: t38+-1 [evidence: library fixer, retail SoulBolt] (CollisionFlags 71, MapCollisionRadius 0.2)
- `Zander.GrandConjurationAbility.base.EnemyBehindWall` knockback.distance@enemy: 0.6+-0.35 -> unknown [rig: behind-wall dummy pose overlaps map geometry (MapCollisionRadius 0.6), knockback starts with a push-out]
- `Zander.MindgameAbility.EX.ex.EnemyCenter` hit@enemy: yes -> no [data-only: MindgameThrow MaxRange 0 / TimeUntilHit 0 lands on Zander's pose the tick after the release (as MirrorImageThrow, v410 StartPosition = TargetPosition 'TargetFromHost'), Radius 0.5 reaches no enemy; the MindgameIllusion2 clone still spawns]
- `Zander.MindgameAbility.EX.ex.EnemyCenter` hit.tick@enemy: t8+-1 -> dropped [data-only: MindgameThrow MaxRange 0 / TimeUntilHit 0 lands on Zander's pose the tick after the release (as MirrorImageThrow, v410 StartPosition = TargetPosition 'TargetFromHost'), Radius 0.5 reaches no enemy; the MindgameIllusion2 clone still spawns]
- `Zander.MindgameAbility.EX.ex.EnemyEdge` hit@enemy: yes -> no [data-only: MindgameThrow MaxRange 0 / TimeUntilHit 0 lands on Zander's pose the tick after the release (as MirrorImageThrow, v410 StartPosition = TargetPosition 'TargetFromHost'), Radius 0.5 reaches no enemy; the MindgameIllusion2 clone still spawns]
- `Zander.MindgameAbility.EX.ex.EnemyEdge` hit.tick@enemy: t8+-1 -> dropped [data-only: MindgameThrow MaxRange 0 / TimeUntilHit 0 lands on Zander's pose the tick after the release (as MirrorImageThrow, v410 StartPosition = TargetPosition 'TargetFromHost'), Radius 0.5 reaches no enemy; the MindgameIllusion2 clone still spawns]
- `Zander.MindgameAbility.EX.ex.EnemyOut` buff:MindgameIllusion2@caster: no -> yes [data-only: CreateObject MindgameIllusion2 (Target = owner) on every landing]
- `Zander.SheepTrickAbility.base.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.SheepTrickAbility.base.Ally` hit.tick@ally: t40+-1 -> dropped [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.SheepTrickAbility.base.Ally` duration:ThePrestige@ally: unknown -> dropped [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.SheepTrickAbility.base.Ally` buff:ThePrestige@ally: unknown unknown -> unknown [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.ThePrestigeAbility.ultimate.EnemyOut` buff:ThePrestige@caster: no -> yes [kit fixer, first 11 kits (replays): ThePrestige spawns regardless of the target range]
- `Zander.LastingFormUpgrade.SheepTrickAbility.rite.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.LastingFormUpgrade.SheepTrickAbility.rite.Ally` hit.tick@ally: t40+-1 -> dropped [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.LastingFormUpgrade.SheepTrickAbility.rite.Ally` duration:ThePrestige@ally: unknown -> dropped [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.LastingFormUpgrade.SheepTrickAbility.rite.Ally` buff:ThePrestige@ally: unknown unknown -> unknown [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.LeadAstrayUpgrade.SheepTrickAbility.rite.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.LeadAstrayUpgrade.SheepTrickAbility.rite.Ally` hit.tick@ally: t40+-1 -> dropped [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.LeadAstrayUpgrade.SheepTrickAbility.rite.Ally` duration:ThePrestige@ally: unknown -> dropped [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.LeadAstrayUpgrade.SheepTrickAbility.rite.Ally` buff:ThePrestige@ally: unknown unknown -> unknown [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.TheBigStageUpgrade.SheepTrickTheBigStageAbility.rite-replace.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.TheBigStageUpgrade.SheepTrickTheBigStageAbility.rite-replace.Ally` hit.tick@ally: t40+-1 -> dropped [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.TheBigStageUpgrade.SheepTrickTheBigStageAbility.rite-replace.Ally` duration:ThePrestige@ally: unknown -> dropped [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.TheBigStageUpgrade.SheepTrickTheBigStageAbility.rite-replace.Ally` buff:ThePrestige@ally: unknown unknown -> unknown [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.TransformationSicknessUpgrade.SheepTrickAbility.rite.Ally` hit@ally: yes -> no [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.TransformationSicknessUpgrade.SheepTrickAbility.rite.Ally` hit.tick@ally: t40+-1 -> dropped [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.TransformationSicknessUpgrade.SheepTrickAbility.rite.Ally` duration:ThePrestige@ally: unknown -> dropped [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]
- `Zander.TransformationSicknessUpgrade.SheepTrickAbility.rite.Ally` buff:ThePrestige@ally: unknown unknown -> unknown [kit fixer, first 11 kits (replays): SheepTrick affects enemies only]

</details>

## Per ability / battlerite

Evidence: `replay` = the item (ability, cast object or rite) has v410/v409 replay evidence (roster readiness v410 releases or rite equipped, or kit gate checks); `drill-only` = only these drills exercise it.

| champion | item | group | family | kit script | evidence | scenarios | pass | fail | unknown |
| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: |
| Alysia | AvalancheAbility | ability | Generic | Kits/Alysia | replay | 4 | 4 | 0 | 0 |
| Alysia | ColdSnapAbility | ability | Throw | Kits/Alysia | replay | 4 | 4 | 0 | 0 |
| Alysia | GlacialPrismAbility | ability | Generic | Kits/Alysia | replay | 1 | 1 | 0 | 0 |
| Alysia | IceBlockAbility | ability | Generic | Kits/Alysia | replay | 2 | 2 | 0 | 0 |
| Alysia | IceLanceAbility | ability | Projectile | Kits/Alysia | replay | 5 | 5 | 0 | 0 |
| Alysia | PolarBarrierAbilityAlt | ability | Generic | - | replay | 3 | 3 | 0 | 0 |
| Alysia | SnowboardAbility | ability | Travel | Kits/Alysia | replay | 3 | 3 | 0 | 0 |
| Alysia | SnowConeAbility | ability | Channel | Kits/Alysia | replay | 4 | 4 | 0 | 0 |
| Alysia | SplinterAbility | ability | Projectile | Kits/Alysia | replay | 4 | 4 | 0 | 0 |
| Alysia | SplinterSecondAbility | ability | Projectile | Kits/Alysia | replay | 4 | 4 | 0 | 0 |
| Alysia | ArcticBlastUpgrade | rite | Generic | Kits/Alysia | drill-only | 1 | 1 | 0 | 0 |
| Alysia | ArcticCloakUpgrade | rite | Throw | Kits/Alysia | replay | 1 | 1 | 0 | 0 |
| Alysia | BlizzardUpgrade | rite | Throw | Kits/Alysia | drill-only | 1 | 1 | 0 | 0 |
| Alysia | CryogenicLanceUpgrade | rite | Projectile | Kits/Alysia | drill-only | 1 | 1 | 0 | 0 |
| Alysia | CrystallineLatticeUpgrade | rite | Generic | Kits/Alysia | replay | 1 | 1 | 0 | 0 |
| Alysia | FigureSkatingUpgrade | rite | Generic | Kits/Alysia | replay | 1 | 1 | 0 | 0 |
| Alysia | FractalUpgrade | rite | Projectile | Kits/Alysia | drill-only | 1 | 1 | 0 | 0 |
| Alysia | FrostNovaUpgrade | rite | Travel | Kits/Alysia | drill-only | 1 | 1 | 0 | 0 |
| Alysia | FrozenMuseUpgrade | rite | Projectile | Kits/Alysia | drill-only | 1 | 1 | 0 | 0 |
| Alysia | IceAgeUpgrade | rite | Throw | Kits/Alysia | drill-only | 1 | 1 | 0 | 0 |
| Alysia | IceBreakerUpgrade | rite | Projectile | Kits/Alysia | replay | 1 | 1 | 0 | 0 |
| Alysia | IceEncompassingUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Alysia | LastMinuteAdjustmentUpgrade | rite | Travel | Kits/Alysia | drill-only | 1 | 1 | 0 | 0 |
| Alysia | PiercingLanceUpgrade | rite | Projectile | Kits/Alysia | drill-only | 1 | 1 | 0 | 0 |
| Alysia | ShatteringBarrierUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Alysia | SnowstormUpgrade | rite | Throw | Kits/Alysia | replay | 1 | 1 | 0 | 0 |
| Alysia | WinterIsComingUpgrade | rite | Generic | Kits/Alysia | drill-only | 1 | 1 | 0 | 0 |
| Ashka | FireballAbility | ability | Projectile | Kits/Ashka | replay | 5 | 5 | 0 | 0 |
| Ashka | FireballSecondAbility | ability | Projectile | Kits/Ashka | replay | 5 | 5 | 0 | 0 |
| Ashka | FireStormAbility | ability | Channel | Kits/Ashka | replay | 2 | 2 | 0 | 0 |
| Ashka | FireWallAbility | ability | Throw | - | replay | 3 | 3 | 0 | 0 |
| Ashka | InfernalDisplacementAbility | ability | Travel | Kits/Ashka | replay | 3 | 3 | 0 | 0 |
| Ashka | MoltenChainsAbility | ability | PBAoE | - | drill-only | 5 | 5 | 0 | 0 |
| Ashka | MoltenFistAbility | ability | Dash | Kits/Ashka | replay | 2 | 2 | 0 | 0 |
| Ashka | SearingDisplacementAbility | ability | Travel | Kits/Ashka | replay | 2 | 2 | 0 | 0 |
| Ashka | SearingFireAbility | ability | Travel | Kits/Ashka | drill-only | 3 | 3 | 0 | 0 |
| Ashka | VolcanoAbility | ability | Throw | Kits/Ashka | replay | 3 | 3 | 0 | 0 |
| Ashka | BlazeNewUpgrade | rite | Travel | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | BlazeUpgrade | rite | Travel | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | BurningFeetUpgrade | rite | Travel | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | CombustionUpgrade | rite | Channel | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | ConflagrationUpgrade | rite | Throw | - | drill-only | 1 | 1 | 0 | 0 |
| Ashka | EmberFireNewUpgrade | rite | Throw | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | EruptionNewUpgrade | rite | Throw | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | FireWardUpgrade | rite | Travel | Kits/Ashka | replay | 1 | 1 | 0 | 0 |
| Ashka | HeatUpgrade | rite | Channel | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | InfernoUpgrade | rite | Throw | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | KnockoutNewUpgrade | rite | Dash | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | MachPunchUpgrade | rite | Dash | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | MagmaNewUpgrade | rite | Projectile | Kits/Ashka | replay | 1 | 1 | 0 | 0 |
| Ashka | MoltenCoreUpgrade | rite | Dash | Kits/Ashka | replay | 1 | 1 | 0 | 0 |
| Ashka | PummelUpgrade | rite | Dash | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | RagingFireUpgrade | rite | Travel | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Ashka | WildfireUpgrade | rite | Channel | Kits/Ashka | drill-only | 1 | 1 | 0 | 0 |
| Bakko | BloodAxeAbility | ability | Projectile | Kits/Bakko | replay | 5 | 5 | 0 | 0 |
| Bakko | BulwarkAbility | ability | Channel | Kits/Bakko | replay | 3 | 3 | 0 | 0 |
| Bakko | HeroicChargeAbility | ability | Dash | Kits/Bakko | replay | 4 | 4 | 0 | 0 |
| Bakko | ShieldDashAbility | ability | Dash | Kits/Bakko | replay | 3 | 3 | 0 | 0 |
| Bakko | ShieldSlamAbility | ability | Dash | Kits/Bakko | drill-only | 4 | 4 | 0 | 0 |
| Bakko | ValiantLeapAbility | ability | Travel | Kits/Bakko | replay | 3 | 3 | 0 | 0 |
| Bakko | WarAxeAbility | ability | Melee | Kits/Bakko | replay | 4 | 4 | 0 | 0 |
| Bakko | WarAxeSecondAbility | ability | Melee | Kits/Bakko | replay | 4 | 4 | 0 | 0 |
| Bakko | WarShoutAbility | ability | PBAoE | Kits/Bakko | replay | 2 | 2 | 0 | 0 |
| Bakko | WarStompAbility | ability | Travel | Kits/Bakko | replay | 4 | 4 | 0 | 0 |
| Bakko | AdrenalineRushUpgrade | rite | Travel | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | AdrenalineSlamUpgrade | rite | Dash | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | AxeAndShieldUpgrade | rite | Melee | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | BraveryUpgrade | rite | Travel | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | DizzyingDashUpgrade | rite | Dash | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | HamstringUpgrade | rite | Projectile | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | HeroicLeapUpgrade | rite | Travel | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | HoldTheLineUpgrade | rite | Channel | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | HowlingAxesUpgrade | rite | Projectile | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | MammothStompUpgrade | rite | Dash | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | MobileDefenceUpgrade | rite | Channel | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | RagingRamUpgrade | rite | Dash | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | RampageUpgrade | rite | PBAoE | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | ShieldBashUpgrade | rite | Dash | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | TheRedAxeUpgrade | rite | Projectile | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Bakko | WarlordsAxeUpgrade | rite | Projectile | Kits/Bakko | drill-only | 1 | 1 | 0 | 0 |
| Blossom | BoomBloomAbility | ability | Projectile | Kits/Blossom | replay | 4 | 4 | 0 | 0 |
| Blossom | ChargedThwackAbility | ability | Projectile | Kits/Blossom | replay | 4 | 4 | 0 | 0 |
| Blossom | ForceOfNatureAbility | ability | Channel | - | drill-only | 3 | 3 | 0 | 0 |
| Blossom | ForestSanctuaryAbility | ability | Throw | Kits/Blossom | drill-only | 4 | 4 | 0 | 0 |
| Blossom | GustAbility | ability | Channel | - | drill-only | 2 | 2 | 0 | 0 |
| Blossom | InstinctAbility | ability | Dash | Kits/Blossom | replay | 3 | 3 | 0 | 0 |
| Blossom | MrStumpyAbility | ability | Throw | Kits/Blossom | drill-only | 3 | 3 | 0 | 0 |
| Blossom | NourishAbility | ability | AOEProjectile | Kits/Blossom | replay | 1 | 1 | 0 | 0 |
| Blossom | SurpriseAbility | ability | Dash | Kits/Blossom | drill-only | 4 | 4 | 0 | 0 |
| Blossom | ThwackAbility | ability | Projectile | Kits/Blossom | replay | 4 | 4 | 0 | 0 |
| Blossom | BloomBurstUpgrade | rite | Projectile | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | CautiousUpgrade | rite | Dash | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | CrescendoUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Blossom | FarewellGiftUpgrade | rite | Dash | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | FlutteringGraceUpgrade | rite | AOEProjectile | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | GrowingPowerUpgrade | rite | Projectile | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | HealthfulBarkUpgrade | rite | Throw | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | HopAndSkipUpgrade | rite | Dash | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | KindheartedUpgrade | rite | AOEProjectile | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | NaturesCycleUpgrade | rite | Projectile | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | NaturesPresenceNewUpgrade | rite | Dash | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | PollenUpgrade | rite | Projectile | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | PuffUpgrade | rite | Projectile | - | drill-only | 1 | 1 | 0 | 0 |
| Blossom | RefreshingSeedUpgrade | rite | Throw | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | SharingUpgrade | rite | Throw | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Blossom | WeakeningPitchUpgrade | rite | Projectile | Kits/Blossom | drill-only | 1 | 1 | 0 | 0 |
| Croak | BladeStrikeAbility | ability | Melee | Kits/Croak | replay | 3 | 3 | 0 | 0 |
| Croak | BladeStrikeChargedAbility | ability | Melee | Kits/Croak | replay | 3 | 3 | 0 | 0 |
| Croak | BladeStrikeSecondAbility | ability | Melee | Kits/Croak | replay | 3 | 3 | 0 | 0 |
| Croak | DeceitAbility | ability | Buff | - | drill-only | 3 | 3 | 0 | 0 |
| Croak | FrogLeapAbility | ability | Travel | Kits/Croak | replay | 2 | 2 | 0 | 0 |
| Croak | FrogLeapRecastAbility | ability | Travel | Kits/Croak | replay | 2 | 2 | 0 | 0 |
| Croak | NewCamouflageAbility | ability | Buff | Kits/Croak | replay | 2 | 2 | 0 | 0 |
| Croak | NoxiousLungeAbility | ability | Dash | Kits/Croak | replay | 2 | 2 | 0 | 0 |
| Croak | SludgeSpitAbility | ability | Projectile | - | drill-only | 5 | 5 | 0 | 0 |
| Croak | ToxinBladesAbility | ability | Buff | - | drill-only | 2 | 2 | 0 | 0 |
| Croak | ToxinMuckAbility | ability | Throw | Kits/Croak | replay | 4 | 4 | 0 | 0 |
| Croak | VenomWindAbility | ability | Dash | Kits/Croak | replay | 3 | 3 | 0 | 0 |
| Croak | CutToTheChaseUpgrade | rite | Melee | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | ExpendUpgrade | rite | Melee | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | FrogSliceNewUpgrade | rite | Dash | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | FrogSliceUpgrade | rite | Dash | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | FrogStrikeUpgrade | rite | Travel | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | InvisibleLeapUpgrade | rite | Travel | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | JungleToadUpgrade | rite | Travel | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | LethalToxinsUpgrade | rite | Throw | Kits/Croak | drill-only | 2 | 2 | 0 | 0 |
| Croak | MaimingCutUpgrade | rite | Travel | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | MendingToxinUpgrade | rite | Throw | Kits/Croak | drill-only | 2 | 2 | 0 | 0 |
| Croak | MomentumUpgrade | rite | Dash | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | NoxiousReactionUpgrade | rite | Dash | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | SlipperySkinUpgrade | rite | Melee | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | SpitSpitSpitUpgrade | rite | Throw | Kits/Croak | drill-only | 2 | 2 | 0 | 0 |
| Croak | TimeToStrikeUpgrade | rite | Melee | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | ToxinTippedUpgrade | rite | Buff | - | drill-only | 1 | 1 | 0 | 0 |
| Croak | TrickeryUpgrade | rite | Dash | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | TwinStrikesUpgrade | rite | Travel | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Croak | VenomStrikeUpgrade | rite | Melee | Kits/Croak | drill-only | 1 | 1 | 0 | 0 |
| Destiny | BlasterAbility | ability | Projectile | Kits/Destiny | replay | 5 | 5 | 0 | 0 |
| Destiny | ChargedBoltAbility | ability | Projectile | Kits/Destiny | replay | 4 | 4 | 0 | 0 |
| Destiny | DefensiveMatrixAbility | ability | Buff | - | drill-only | 3 | 3 | 0 | 0 |
| Destiny | MagneticOrbAlternateAbility | ability | Channel | Kits/Destiny | replay | 2 | 2 | 0 | 0 |
| Destiny | MegaSphereAbility | ability | Projectile | Kits/Destiny | replay | 4 | 4 | 0 | 0 |
| Destiny | PinballAbility | ability | Dash | Kits/Destiny | replay | 4 | 4 | 0 | 0 |
| Destiny | PlasmaPrisonAbility | ability | Throw | - | replay | 4 | 4 | 0 | 0 |
| Destiny | PlasmaWallAbility | ability | Throw | - | drill-only | 3 | 3 | 0 | 0 |
| Destiny | SkyStrikeCounterAbility | ability | Channel | Kits/Destiny | replay | 2 | 2 | 0 | 0 |
| Destiny | BumperBallUpgrade | rite | Dash | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Destiny | DefenseProtocolUpgrade | rite | Buff | - | drill-only | 1 | 1 | 0 | 0 |
| Destiny | DispatchUpgrade | rite | Travel | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Destiny | ExpansionPackUpgrade | rite | Projectile | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Destiny | GlobeTrotterUpgrade | rite | Channel | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Destiny | HealingPlasmaUpgrade | rite | Channel | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Destiny | IOThrottlingUpgrade | rite | Channel | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Destiny | JackpotUpgrade | rite | Dash | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Destiny | LastingPlasmaUpgrade | rite | Throw | - | drill-only | 1 | 1 | 0 | 0 |
| Destiny | PlasmaAcceleratorUpgrade | rite | Throw | - | drill-only | 1 | 1 | 0 | 0 |
| Destiny | PlasmaBoosterUpgrade | rite | Throw | - | drill-only | 1 | 1 | 0 | 0 |
| Destiny | PlasmaInfusionUpgrade | rite | Projectile | Kits/Destiny | drill-only | 2 | 2 | 0 | 0 |
| Destiny | PlasmaProtocolUpgrade | rite | Projectile | Kits/Destiny | drill-only | 2 | 2 | 0 | 0 |
| Destiny | PlasmaRainsFromAboveUpgrade | rite | Channel | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Destiny | PowerAttachmentUpgrade | rite | Projectile | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Destiny | ReboundUpgrade | rite | Channel | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Destiny | SilencingBlastUpgrade | rite | Projectile | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Destiny | SizzleUpgrade | rite | Throw | - | drill-only | 1 | 1 | 0 | 0 |
| Destiny | TransformerUpgrade | rite | Dash | Kits/Destiny | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | ArcaneBarrierAbility | ability | Channel | - | drill-only | 2 | 2 | 0 | 0 |
| Ezmo | ArcaneFireAbility | ability | Projectile | Kits/Ezmo | replay | 5 | 5 | 0 | 0 |
| Ezmo | ArcaneWardAbility | ability | Generic | - | drill-only | 2 | 2 | 0 | 0 |
| Ezmo | ChaosGripAbility | ability | Projectile | Kits/Ezmo | replay | 4 | 4 | 0 | 0 |
| Ezmo | DisplaceAbility | ability | Travel | Kits/Ezmo | replay | 2 | 2 | 0 | 0 |
| Ezmo | DisplaceRecastAbility | ability | Travel | Kits/Ezmo | drill-only | 2 | 2 | 0 | 0 |
| Ezmo | GrimoireOfChaosAbility | ability | Throw | - | drill-only | 4 | 4 | 0 | 0 |
| Ezmo | ShackleAbility | ability | Throw | Kits/Ezmo | replay | 3 | 3 | 0 | 0 |
| Ezmo | SiphonLifeAbility | ability | Channel | Kits/Ezmo | replay | 4 | 4 | 0 | 0 |
| Ezmo | TomeOfDestructionAbility | ability | Buff | Kits/Ezmo | replay | 2 | 2 | 0 | 0 |
| Ezmo | ArcaneBarrageUpgrade | rite | Projectile | - | drill-only | 2 | 2 | 0 | 0 |
| Ezmo | BoltedUpgrade | rite | Throw | Kits/Ezmo | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | ChaosBarrageUpgrade | rite | Travel | Kits/Ezmo | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | CollapseUpgrade | rite | Projectile | Kits/Ezmo | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | DisruptionUpgrade | rite | Projectile | Kits/Ezmo | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | ExhaustUpgrade | rite | Projectile | Kits/Ezmo | drill-only | 2 | 2 | 0 | 0 |
| Ezmo | FaceMeltUpgrade | rite | Throw | Kits/Ezmo | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | GrimoireOfDeathUpgrade | rite | Throw | - | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | ImpRushNewUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | KeepAwayUpgrade | rite | Projectile | Kits/Ezmo | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | SpellEaterUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | TomeOfRestorationUpgrade | rite | Buff | Kits/Ezmo | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | UndermineUpgrade | rite | Throw | Kits/Ezmo | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | WarlocksGripUpgrade | rite | Projectile | Kits/Ezmo | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | WhizzUpgrade | rite | Travel | Kits/Ezmo | drill-only | 1 | 1 | 0 | 0 |
| Ezmo | WreakHavocUpgrade | rite | Travel | Kits/Ezmo | drill-only | 1 | 1 | 0 | 0 |
| Freya | BashComboAbility | ability | Melee | Kits/Freya | replay | 5 | 5 | 0 | 0 |
| Freya | BashComboSecondAbility | ability | Melee | Kits/Freya | replay | 5 | 5 | 0 | 0 |
| Freya | BashComboThirdAbility | ability | Melee | Kits/Freya | replay | 5 | 5 | 0 | 0 |
| Freya | ChargedStrikeAbility | ability | Melee | Kits/Freya | replay | 6 | 6 | 0 | 0 |
| Freya | ElectricShieldAbility | ability | Channel | Kits/Freya | replay | 3 | 3 | 0 | 0 |
| Freya | LightningStrikeAbility | ability | Travel | Kits/Freya | replay | 4 | 4 | 0 | 0 |
| Freya | ShockVaultAbility | ability | Travel | Kits/Freya | replay | 4 | 4 | 0 | 0 |
| Freya | SpringAbility | ability | Travel | Kits/Freya | replay | 3 | 3 | 0 | 0 |
| Freya | StormMaceAbility | ability | Projectile | Kits/Freya | replay | 6 | 6 | 0 | 0 |
| Freya | ThunderClapAbility | ability | Travel | Kits/Freya | replay | 3 | 3 | 0 | 0 |
| Freya | ThunderSlamAbility | ability | Travel | Kits/Freya | replay | 4 | 4 | 0 | 0 |
| Freya | DischargeUpgrade | rite | Melee | Kits/Freya | drill-only | 1 | 1 | 0 | 0 |
| Freya | ElectricConductionUpgrade | rite | Travel | Kits/Freya | replay | 1 | 1 | 0 | 0 |
| Freya | HammerTimeUpgrade | rite | Channel | Kits/Freya | replay | 1 | 1 | 0 | 0 |
| Freya | LightningRodUpgrade | rite | Travel | Kits/Freya | replay | 1 | 1 | 0 | 0 |
| Freya | LightningSpeedUpgrade | rite | Travel | Kits/Freya | drill-only | 1 | 1 | 0 | 0 |
| Freya | OverchargeUpgrade | rite | Channel | Kits/Freya | drill-only | 1 | 1 | 0 | 0 |
| Freya | PositiveChargeUpgrade | rite | Melee | Kits/Freya | replay | 1 | 1 | 0 | 0 |
| Freya | RollingThunderUpgrade | rite | Travel | Kits/Freya | drill-only | 1 | 1 | 0 | 0 |
| Freya | StaticHammersUpgrade | rite | Melee | Kits/Freya | drill-only | 1 | 1 | 0 | 0 |
| Freya | SurgeUpgrade | rite | Melee | Kits/Freya | drill-only | 2 | 2 | 0 | 0 |
| Freya | TempestUpgrade | rite | Projectile | Kits/Freya | drill-only | 1 | 1 | 0 | 0 |
| Freya | ThunderBoltUpgrade | rite | Projectile | Kits/Freya | drill-only | 1 | 1 | 0 | 0 |
| Freya | ThunderingSpringUpgrade | rite | Travel | Kits/Freya | drill-only | 1 | 1 | 0 | 0 |
| Freya | ThunderstruckUpgrade | rite | Travel | Kits/Freya | replay | 1 | 1 | 0 | 0 |
| Freya | TorrentUpgrade | rite | Travel | Kits/Freya | drill-only | 1 | 1 | 0 | 0 |
| Freya | TwinHammersUpgrade | rite | Projectile | Kits/Freya | drill-only | 1 | 1 | 0 | 0 |
| Iva | BoomstickAbility | ability | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Iva | ConcussionShotAbility | ability | Projectile | Kits/Iva | replay | 5 | 5 | 0 | 0 |
| Iva | FlameThrowerAbility | ability | Channel | Kits/Iva | replay | 3 | 3 | 0 | 0 |
| Iva | JetPackAbility | ability | Travel | Kits/Iva | replay | 2 | 2 | 0 | 0 |
| Iva | MachineGunAbility | ability | Channel | - | drill-only | 3 | 3 | 0 | 0 |
| Iva | RocketLauncherAbility | ability | Projectile | Kits/Iva | replay | 5 | 5 | 0 | 0 |
| Iva | TazerAbility | ability | Projectile:Bouncing | Kits/Iva | replay | 3 | 3 | 0 | 0 |
| Iva | TractorBeamAbility | ability | Channel | Kits/Iva | replay | 2 | 2 | 0 | 0 |
| Iva | ZapAbility | ability | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Iva | AllSystemsOperationalUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Iva | BlastShieldUpgradeEngi | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Iva | BoomUpgrade | rite | Projectile | Kits/Iva | drill-only | 1 | 1 | 0 | 0 |
| Iva | ConductorUpgrade | rite | Projectile:Bouncing | Kits/Iva | drill-only | 1 | 1 | 0 | 0 |
| Iva | DurableShieldNewUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Iva | EMPUpgrade | rite | Projectile:Bouncing | Kits/Iva | drill-only | 1 | 1 | 0 | 0 |
| Iva | FlipTheSwitchUpgrade | rite | Channel | Kits/Iva | drill-only | 1 | 1 | 0 | 0 |
| Iva | GungeUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Iva | HeavyRocketUpgrade | rite | Projectile | Kits/Iva | drill-only | 1 | 1 | 0 | 0 |
| Iva | HyperspeedUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Iva | IgnitingSparkUpgrade | rite | Projectile:Bouncing | Kits/Iva | drill-only | 1 | 1 | 0 | 0 |
| Iva | OilBlasterUpgrade | rite | Travel | Kits/Iva | drill-only | 1 | 1 | 0 | 0 |
| Iva | OilBlindUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Iva | RocketBoostersUpgrade | rite | Travel | Kits/Iva | drill-only | 1 | 1 | 0 | 0 |
| Iva | StockpileNewUpgrade | rite | Projectile | Kits/Iva | drill-only | 1 | 1 | 0 | 0 |
| Iva | TractorPulseUpgrade | rite | Channel | Kits/Iva | drill-only | 1 | 1 | 0 | 0 |
| Iva | UTurnUpgrade | rite | Travel | Kits/Iva | drill-only | 1 | 1 | 0 | 0 |
| Jade | BlastVaultAbility | ability | Travel | Kits/Jade | replay | 2 | 2 | 0 | 0 |
| Jade | DisablingShotAbility | ability | Projectile | Kits/Jade | replay | 6 | 6 | 0 | 0 |
| Jade | ExplosiveShellsAbility | ability | Channel | Kits/Jade | replay | 3 | 3 | 0 | 0 |
| Jade | JunkShotAbility | ability | Generic | - | drill-only | 3 | 3 | 0 | 0 |
| Jade | RevolverShotAbility | ability | Projectile | Kits/Jade | replay | 5 | 5 | 0 | 0 |
| Jade | RevolverShotSecondAbility | ability | Projectile | Kits/Jade | replay | 5 | 5 | 0 | 0 |
| Jade | SmokeBombAbility | ability | Generic | Kits/Jade | replay | 2 | 2 | 0 | 0 |
| Jade | SnapShotAbility | ability | Projectile | Kits/Jade | replay | 5 | 5 | 0 | 0 |
| Jade | SnipeAbility | ability | Projectile | Kits/Jade | replay | 4 | 4 | 0 | 0 |
| Jade | StealthAbility | ability | Buff | Kits/Jade | replay | 2 | 2 | 0 | 0 |
| Jade | AmbushUpgrade | rite | Buff | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | BlackPowderUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Jade | BlastingPistolsUpgrade | rite | Travel | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | ConcussionBombUpgrade | rite | Travel | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | DeadlyFocusUpgrade | rite | Projectile | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | DelightUpgrade | rite | Projectile | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | DesperadoUpgrade | rite | Projectile | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | DriveUpgrade | rite | Projectile | Kits/Jade | drill-only | 2 | 2 | 0 | 0 |
| Jade | EvasiveMeasuresUpgrade | rite | Travel | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | ExplosiveJumpUpgrade | rite | Travel | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | FarewellPresentUpgrade | rite | Buff | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | GunslingerUpgrade | rite | Projectile | Kits/Jade | drill-only | 2 | 2 | 0 | 0 |
| Jade | MagicBulletUpgrade | rite | Projectile | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | ShadowShotUpgrade | rite | Projectile | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | ShrapnelUpgrade | rite | Channel | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | SurpriseShotUpgrade | rite | Projectile | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jade | ThroughTheShadowsUpgrade | rite | Buff | Kits/Jade | drill-only | 1 | 1 | 0 | 0 |
| Jamila | AssassinsCutAbility | ability | Melee | Kits/Jamila | replay | 3 | 3 | 0 | 0 |
| Jamila | AssassinsCutFourthAbility | ability | Melee | Kits/Jamila | replay | 3 | 3 | 0 | 0 |
| Jamila | AssassinsCutSecondAbility | ability | Melee | Kits/Jamila | replay | 3 | 3 | 0 | 0 |
| Jamila | AssassinsCutThirdAbility | ability | Melee | Kits/Jamila | replay | 3 | 3 | 0 | 0 |
| Jamila | BloodKunaiAbility | ability | Projectile | Kits/Jamila | replay | 5 | 5 | 0 | 0 |
| Jamila | DeadlyBlowAbility | ability | Melee | Kits/Jamila | replay | 4 | 4 | 0 | 0 |
| Jamila | ElusiveStrikeChargedAbility | ability | Dash | Kits/Jamila | replay | 2 | 2 | 0 | 0 |
| Jamila | HookShotAbility | ability | Projectile | Kits/Jamila | replay | 4 | 4 | 0 | 0 |
| Jamila | PhantomShadowAbility | ability | Generic | - | drill-only | 4 | 4 | 0 | 0 |
| Jamila | PuncturingStrikeAbility | ability | Dash | Kits/Jamila | replay | 6 | 6 | 0 | 0 |
| Jamila | ShadowStalkAbility | ability | Channel | Kits/Jamila | replay | 2 | 2 | 0 | 0 |
| Jamila | ShadowStarAbility | ability | Projectile:Bouncing | Kits/Jamila | replay | 3 | 3 | 0 | 0 |
| Jamila | AgileShadowUpgrade | rite | Channel | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | BladeSwirlUpgrade | rite | Channel | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | BurdeningWoundsUpgrade | rite | Projectile:Bouncing | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | CrimsonBlurUpgrade | rite | Channel | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | CrippleUpgrade | rite | Dash | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | DeadlyStarUpgrade | rite | Projectile:Bouncing | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | DeceptiveMomentumUpgrade | rite | Projectile | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | DrawingBloodUpgrade | rite | Channel | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | ElusiveStarsUpgrade | rite | Dash | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | FiringMechanismUpgrade | rite | Projectile | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | GoingForTheThroatUpgrade | rite | Melee | Kits/Jamila | drill-only | 2 | 2 | 0 | 0 |
| Jamila | MomentumStrikeUpgrade | rite | Projectile | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | PhantomBladesUpgrade | rite | Channel | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | PowerHookUpgrade | rite | Projectile | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | PushOffUpgrade | rite | Dash | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | QuickStrikeUpgrade | rite | Dash | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | QuickStrikeUpgradeOld | rite | Dash | Kits/Jamila | drill-only | 1 | 0 | 0 | 1 |
| Jamila | ShadowDoubleUpgrade | rite | Generic | - | drill-only | 1 | 0 | 0 | 1 |
| Jamila | ShroudOfShadowsUpgrade | rite | Channel | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jamila | TasteOfBloodUpgrade | rite | Projectile:Bouncing | Kits/Jamila | drill-only | 1 | 1 | 0 | 0 |
| Jumong | BearTrapAbility | ability | Throw | Kits/Jumong | drill-only | 4 | 4 | 0 | 0 |
| Jumong | BlackArrowAbility | ability | Generic | - | drill-only | 4 | 4 | 0 | 0 |
| Jumong | BlackArrowRecastAbility | ability | Travel | Kits/Jumong | drill-only | 3 | 0 | 0 | 3 |
| Jumong | DragonSlayerAbility | ability | Projectile | Kits/Jumong | replay | 7 | 7 | 0 | 0 |
| Jumong | GuidedArrowAbility | ability | Projectile:Bouncing | Kits/Jumong | replay | 5 | 5 | 0 | 0 |
| Jumong | HuntingArrowAbility | ability | Projectile | Kits/Jumong | replay | 5 | 5 | 0 | 0 |
| Jumong | ProwlAbility | ability | Buff | Kits/Jumong | replay | 3 | 3 | 0 | 0 |
| Jumong | RainOfArrowsAbility | ability | Generic | - | drill-only | 4 | 4 | 0 | 0 |
| Jumong | RainOfArrowsRecastAbility | ability | Throw | - | drill-only | 4 | 0 | 0 | 4 |
| Jumong | SeekersArrowAbility | ability | Projectile | Kits/Jumong | drill-only | 6 | 6 | 0 | 0 |
| Jumong | SteadyShotAbility | ability | Generic | - | drill-only | 4 | 4 | 0 | 0 |
| Jumong | SteadyShotRecastAbility | ability | Projectile | Kits/Jumong | replay | 5 | 0 | 0 | 5 |
| Jumong | ArrowStormUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Jumong | DeadeyeUpgrade | rite | Projectile | Kits/Jumong | drill-only | 2 | 2 | 0 | 0 |
| Jumong | DeadlyTrapUpgrade | rite | Throw | Kits/Jumong | drill-only | 1 | 1 | 0 | 0 |
| Jumong | DeathMarkUpgrade | rite | Projectile | Kits/Jumong | drill-only | 1 | 1 | 0 | 0 |
| Jumong | DisablingTrapUpgrade | rite | Throw | Kits/Jumong | drill-only | 1 | 1 | 0 | 0 |
| Jumong | HailUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Jumong | MarkedPreyUpgrade | rite | Throw | Kits/Jumong | drill-only | 1 | 1 | 0 | 0 |
| Jumong | MarksmanUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Jumong | PantherUpgrade | rite | Buff | Kits/Jumong | drill-only | 1 | 1 | 0 | 0 |
| Jumong | PerfectShotUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Jumong | PowerShotUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Jumong | PrecisionUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Jumong | RejuvenatingShotUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Jumong | TrapperUpgrade | rite | Throw | Kits/Jumong | drill-only | 1 | 1 | 0 | 0 |
| Jumong | ViperUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Lucie | BarrierAbility | ability | Generic | - | replay | 1 | 1 | 0 | 0 |
| Lucie | ClarityPotionAbility | ability | Throw | Kits/Lucie | replay | 3 | 3 | 0 | 0 |
| Lucie | CripplingGooAbility | ability | Throw | Kits/Lucie | replay | 4 | 4 | 0 | 0 |
| Lucie | DeadlyInjectionAbility | ability | Projectile | Kits/Lucie | replay | 5 | 5 | 0 | 0 |
| Lucie | HealingPotionAbility | ability | AOEProjectile | Kits/Lucie | replay | 1 | 1 | 0 | 0 |
| Lucie | PanicFlaskAbility | ability | Projectile | Kits/Lucie | replay | 4 | 4 | 0 | 0 |
| Lucie | PetrifyDartAbility | ability | Projectile | Kits/Lucie | drill-only | 6 | 6 | 0 | 0 |
| Lucie | RollAbility | ability | Dash | Kits/Lucie | replay | 2 | 2 | 0 | 0 |
| Lucie | ToxicBoltAbility | ability | Projectile | Kits/Lucie | replay | 4 | 4 | 0 | 0 |
| Lucie | AdhesiveComponentUpgrade | rite | Throw | Kits/Lucie | drill-only | 1 | 1 | 0 | 0 |
| Lucie | AlacrityUpgrade | rite | Generic | - | replay | 1 | 1 | 0 | 0 |
| Lucie | BlastShieldUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Lucie | ChaosUpgrade | rite | Projectile | Kits/Lucie | drill-only | 1 | 1 | 0 | 0 |
| Lucie | CompanionPotionUpgrade | rite | AOEProjectile | Kits/Lucie | replay | 1 | 1 | 0 | 0 |
| Lucie | DeadlyBrewUpgrade | rite | Projectile | Kits/Lucie | drill-only | 1 | 1 | 0 | 0 |
| Lucie | DynamicSolutionUpgrade | rite | Throw | Kits/Lucie | drill-only | 1 | 1 | 0 | 0 |
| Lucie | FullyStockedUpgrade | rite | Throw | Kits/Lucie | drill-only | 1 | 1 | 0 | 0 |
| Lucie | HysteriaUpgrade | rite | Projectile | Kits/Lucie | drill-only | 1 | 1 | 0 | 0 |
| Lucie | PotencyUpgrade | rite | Throw | Kits/Lucie | replay | 1 | 1 | 0 | 0 |
| Lucie | SiegeBarrier | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Lucie | StickyGooUpgrade | rite | Throw | Kits/Lucie | drill-only | 1 | 1 | 0 | 0 |
| Lucie | StimulantUpgrade | rite | AOEProjectile | Kits/Lucie | replay | 1 | 1 | 0 | 0 |
| Lucie | SwiftRollUpgrade | rite | Dash | Kits/Lucie | drill-only | 1 | 1 | 0 | 0 |
| Lucie | ToxicReaction | rite | Throw | Kits/Lucie | drill-only | 1 | 1 | 0 | 0 |
| Lucie | VampiricToxicUpgrade | rite | Projectile | Kits/Lucie | drill-only | 1 | 1 | 0 | 0 |
| Lucie | WeakeningToxicUpgrade | rite | Projectile | Kits/Lucie | replay | 1 | 1 | 0 | 0 |
| Oldur | ChronoBoltAbility | ability | Projectile | Kits/Oldur | replay | 5 | 5 | 0 | 0 |
| Oldur | ChronofluxAbility | ability | Throw | - | drill-only | 4 | 4 | 0 | 0 |
| Oldur | QuicksandAbility | ability | Throw | Kits/Oldur | replay | 3 | 3 | 0 | 0 |
| Oldur | RejuvenatingSandsAbility | ability | AOEProjectile | Kits/Oldur | replay | 1 | 1 | 0 | 0 |
| Oldur | SandsOfTimeAbility | ability | Projectile | Kits/Oldur | replay | 4 | 4 | 0 | 0 |
| Oldur | ShiftingSandsAbility | ability | Travel | Kits/Oldur | replay | 3 | 3 | 0 | 0 |
| Oldur | StoneGlassAbility | ability | PBAoE | Kits/Oldur | replay | 3 | 3 | 0 | 0 |
| Oldur | TimeBenderAbility | ability | Channel | - | replay | 2 | 2 | 0 | 0 |
| Oldur | TimeBenderRecastAbility | ability | Generic | - | drill-only | 3 | 3 | 0 | 0 |
| Oldur | TimeTravelAbility | ability | Generic | - | drill-only | 2 | 2 | 0 | 0 |
| Oldur | ChronoShiftUpgrade | rite | Travel | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | DehydrationNewUpgrade | rite | Projectile | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | DrainNewUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Oldur | EarthBombUpgrade | rite | Projectile | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | EternalDunesUpgrade | rite | Throw | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | PassageOfTimeNewUpgrade | rite | Travel | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | RecreateUpgrade | rite | Travel | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | RenewUpgrade | rite | AOEProjectile | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | ReversalUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Oldur | RewindUpgrade | rite | AOEProjectile | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | SandStormNewUpgrade | rite | Travel | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | SandStruckUpgrade | rite | Throw | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | SandTombUpgrade | rite | Throw | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | SharedFateUpgrade | rite | Projectile | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | StolenPowerUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Oldur | TemporalStrikeUpgrade | rite | PBAoE | Kits/Oldur | drill-only | 1 | 1 | 0 | 0 |
| Oldur | TimeWalkerNewUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Pearl | BubbleBarrierAbility | ability | Throw | - | drill-only | 4 | 4 | 0 | 0 |
| Pearl | BubbleShieldAbility | ability | Generic | Kits/Pearl | replay | 2 | 2 | 0 | 0 |
| Pearl | DiveAbility | ability | Travel | Kits/Pearl | replay | 3 | 3 | 0 | 0 |
| Pearl | HealingWaveAbility | ability | Channel | - | drill-only | 3 | 3 | 0 | 0 |
| Pearl | JawsAbility | ability | Throw | - | drill-only | 5 | 5 | 0 | 0 |
| Pearl | OverflowAbility | ability | Generic | - | drill-only | 5 | 5 | 0 | 0 |
| Pearl | TidalWaveAbility | ability | Channel | Kits/Pearl | replay | 4 | 4 | 0 | 0 |
| Pearl | UnstableBubbleAbility | ability | Throw | - | drill-only | 5 | 5 | 0 | 0 |
| Pearl | VolatileWaterAbility | ability | Projectile | Kits/Pearl | replay | 5 | 5 | 0 | 0 |
| Pearl | FountainUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Pearl | GushUpgrade | rite | Channel | Kits/Pearl | drill-only | 1 | 1 | 0 | 0 |
| Pearl | OceanSageUpgrade | rite | Throw | - | drill-only | 1 | 1 | 0 | 0 |
| Pearl | OceanTideUpgrade | rite | Travel | Kits/Pearl | drill-only | 1 | 1 | 0 | 0 |
| Pearl | RipplingWatersUpgrade | rite | Projectile | Kits/Pearl | drill-only | 1 | 1 | 0 | 0 |
| Pearl | RiptideUpgrade | rite | Travel | Kits/Pearl | drill-only | 1 | 1 | 0 | 0 |
| Pearl | SeaBubbleUpgrade | rite | Channel | Kits/Pearl | drill-only | 1 | 1 | 0 | 0 |
| Pearl | SoakingWetUpgrade | rite | Projectile | Kits/Pearl | drill-only | 1 | 1 | 0 | 0 |
| Pearl | SplashDamageUpgrade | rite | Projectile | Kits/Pearl | drill-only | 1 | 1 | 0 | 0 |
| Pearl | SpringWaterUpgrade | rite | Travel | Kits/Pearl | drill-only | 1 | 1 | 0 | 0 |
| Pearl | TastyFishUpgrade | rite | Throw | - | drill-only | 1 | 1 | 0 | 0 |
| Pearl | TerrorOfTheDeepUpgrade | rite | Throw | - | drill-only | 1 | 1 | 0 | 0 |
| Pearl | TsunamiUpgrade | rite | Channel | Kits/Pearl | drill-only | 1 | 1 | 0 | 0 |
| Pearl | WaterWalkNewUpgrade | rite | Throw | - | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | ArachnophobiaAbility | ability | Throw | Kits/Pestilus | replay | 3 | 3 | 0 | 0 |
| Pestilus | BloodsuckerAbility | ability | Projectile | Kits/Pestilus | replay | 5 | 5 | 0 | 0 |
| Pestilus | BrainBugAbility | ability | Projectile | - | drill-only | 5 | 5 | 0 | 0 |
| Pestilus | InfestAbility | ability | Travel | Kits/Pestilus | replay | 3 | 3 | 0 | 0 |
| Pestilus | MothAbility | ability | Projectile | Kits/Pestilus | replay | 5 | 5 | 0 | 0 |
| Pestilus | QueenAbility | ability | Throw | Kits/Pestilus | replay | 3 | 3 | 0 | 0 |
| Pestilus | ScarabPackAbility | ability | Buff | - | drill-only | 3 | 3 | 0 | 0 |
| Pestilus | SwarmAbility | ability | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | VomitAbility | ability | Melee | - | drill-only | 5 | 5 | 0 | 0 |
| Pestilus | BloodLeecherUpgrade | rite | Projectile | Kits/Pestilus | drill-only | 2 | 2 | 0 | 0 |
| Pestilus | BroodmotherNewUpgrade | rite | Throw | Kits/Pestilus | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | ColonyUpgrade | rite | Projectile | Kits/Pestilus | drill-only | 2 | 2 | 0 | 0 |
| Pestilus | DefilerNewUpgrade | rite | Travel | Kits/Pestilus | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | DisperseUpgrade | rite | Travel | Kits/Pestilus | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | EggCarrierUpgrade | rite | Throw | Kits/Pestilus | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | HeartOfTheSwarmUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | HiveMindUpgrade | rite | Throw | Kits/Pestilus | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | InsectivoreUpgrade | rite | Projectile | Kits/Pestilus | drill-only | 2 | 2 | 0 | 0 |
| Pestilus | LordOfTheFliesNewUpgrade | rite | Buff | - | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | OverlordUpgrade | rite | Projectile | Kits/Pestilus | drill-only | 2 | 2 | 0 | 0 |
| Pestilus | ProliferateUpgrade | rite | Projectile | Kits/Pestilus | drill-only | 2 | 2 | 0 | 0 |
| Pestilus | SacrificeUpgrade | rite | Throw | Kits/Pestilus | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | ScourgeUpgrade | rite | Travel | Kits/Pestilus | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | SpiderlingVenomUpgrade | rite | Throw | Kits/Pestilus | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | SporesUpgrade | rite | Travel | Kits/Pestilus | drill-only | 1 | 1 | 0 | 0 |
| Pestilus | SwarmQueenUpgrade | rite | Throw | Kits/Pestilus | drill-only | 1 | 1 | 0 | 0 |
| Poloma | AncestralSpiritAbility | ability | Channel | Kits/Poloma | replay | 3 | 3 | 0 | 0 |
| Poloma | MalevolentSpiritAbility | ability | Projectile:Bouncing | Kits/Poloma | replay | 3 | 3 | 0 | 0 |
| Poloma | OtherSideAbility | ability | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Poloma | PixieAbility | ability | Buff | Kits/Poloma | replay | 2 | 2 | 0 | 0 |
| Poloma | SoulBoltAbility | ability | Projectile | Kits/Poloma | replay | 5 | 5 | 0 | 0 |
| Poloma | SoulDrainAbility | ability | PBAoE | Kits/Poloma | replay | 5 | 5 | 0 | 0 |
| Poloma | SoulTransferAbility | ability | Projectile | Kits/Poloma | replay | 5 | 5 | 0 | 0 |
| Poloma | SoulTransferRecastAbility | ability | Travel | Kits/Poloma | replay | 2 | 2 | 0 | 0 |
| Poloma | SpiritGuideAbility | ability | Projectile | Kits/Poloma | replay | 5 | 5 | 0 | 0 |
| Poloma | SpiritGuideRecastAbility | ability | Travel | Kits/Poloma | replay | 2 | 2 | 0 | 0 |
| Poloma | SpiritRiftAbility | ability | PBAoE | Kits/Poloma | replay | 4 | 4 | 0 | 0 |
| Poloma | AffectionUpgrade | rite | Projectile:Bouncing | Kits/Poloma | replay | 1 | 1 | 0 | 0 |
| Poloma | CondemnUpgrade | rite | Channel | Kits/Poloma | drill-only | 1 | 1 | 0 | 0 |
| Poloma | DarkSoulsUpgrade | rite | Projectile | Kits/Poloma | drill-only | 2 | 2 | 0 | 0 |
| Poloma | DireWolfUpgrade | rite | Projectile:Bouncing | Kits/Poloma | drill-only | 1 | 1 | 0 | 0 |
| Poloma | EquilibriumUpgrade | rite | Channel | Kits/Poloma | drill-only | 1 | 1 | 0 | 0 |
| Poloma | GhostlyStrikeUpgrade | rite | Projectile | Kits/Poloma | replay | 2 | 2 | 0 | 0 |
| Poloma | IntoTheRealmUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Poloma | PhantasmUpgrade | rite | Projectile | Kits/Poloma | drill-only | 2 | 2 | 0 | 0 |
| Poloma | PixieDustUpgrade | rite | Buff | Kits/Poloma | drill-only | 1 | 1 | 0 | 0 |
| Poloma | ShimmeringBondUpgrade | rite | Projectile | Kits/Poloma | drill-only | 2 | 2 | 0 | 0 |
| Poloma | SilverFangUpgrade | rite | Projectile:Bouncing | Kits/Poloma | drill-only | 1 | 1 | 0 | 0 |
| Poloma | SoulEssenceUpgrade | rite | PBAoE | Kits/Poloma | replay | 2 | 2 | 0 | 0 |
| Poloma | SoulTheftNewUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Poloma | SpecterUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Poloma | SpiritualWindUpgrade | rite | PBAoE | Kits/Poloma | replay | 2 | 2 | 0 | 0 |
| Poloma | SpiritWalkerUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Poloma | VengefulSpiritUpgrade | rite | Projectile | Kits/Poloma | replay | 2 | 2 | 0 | 0 |
| Raigon | DragonPalmAbility | ability | Dash | Kits/Raigon | replay | 3 | 3 | 0 | 0 |
| Raigon | HeavenlyStrikeAbility | ability | Travel | Kits/Raigon | replay | 3 | 3 | 0 | 0 |
| Raigon | ParryAbility | ability | Channel | Kits/Raigon | replay | 3 | 3 | 0 | 0 |
| Raigon | RetributionAbility | ability | Dash | Kits/Raigon | replay | 3 | 3 | 0 | 0 |
| Raigon | SeismicShockAbility | ability | Projectile | Kits/Raigon | replay | 5 | 5 | 0 | 0 |
| Raigon | SlicingWindsActivateAbility | ability | Generic | Kits/Raigon | drill-only | 3 | 3 | 0 | 0 |
| Raigon | SwordSlashAbility | ability | Melee | Kits/Raigon | replay | 4 | 4 | 0 | 0 |
| Raigon | SwordSlashSecondAbility | ability | Melee | Kits/Raigon | replay | 4 | 4 | 0 | 0 |
| Raigon | TectonicShockAbility | ability | Projectile | Kits/Raigon | drill-only | 6 | 6 | 0 | 0 |
| Raigon | WrathOfTheTigerAbility | ability | Dash | Kits/Raigon | replay | 4 | 4 | 0 | 0 |
| Raigon | AcrobaticsUpgrade | rite | Travel | Kits/Raigon | drill-only | 1 | 1 | 0 | 0 |
| Raigon | AerialStrikeUpgrade | rite | Travel | Kits/Raigon | drill-only | 1 | 0 | 0 | 1 |
| Raigon | BindingLightUpgrade | rite | Dash | Kits/Raigon | replay | 1 | 1 | 0 | 0 |
| Raigon | DragonMasteryUpgrade | rite | Dash | Kits/Raigon | drill-only | 1 | 1 | 0 | 0 |
| Raigon | DuelistUpgrade | rite | Channel | Kits/Raigon | drill-only | 1 | 1 | 0 | 0 |
| Raigon | HawkDiveUpgrade | rite | Travel | Kits/Raigon | drill-only | 1 | 1 | 0 | 0 |
| Raigon | HeadlongRushUpgrade | rite | Dash | Kits/Raigon | drill-only | 1 | 1 | 0 | 0 |
| Raigon | InvigorateUpgrade | rite | Channel | Kits/Raigon | replay | 1 | 1 | 0 | 0 |
| Raigon | OverflowingPowerUpgrade | rite | Travel | Kits/Raigon | replay | 1 | 1 | 0 | 0 |
| Raigon | PerilousHeightUpgrade | rite | Projectile | Kits/Raigon | replay | 1 | 1 | 0 | 0 |
| Raigon | RiposteUpgrade | rite | Buff | Kits/Raigon | drill-only | 1 | 1 | 0 | 0 |
| Raigon | RoyalDescentUpgrade | rite | Travel | Kits/Raigon | replay | 1 | 1 | 0 | 0 |
| Raigon | SeismicRetributionUpgrade | rite | Projectile | Kits/Raigon | drill-only | 1 | 1 | 0 | 0 |
| Raigon | SoaringSpeedUpgrade | rite | Projectile | Kits/Raigon | drill-only | 1 | 1 | 0 | 0 |
| Raigon | TheTigerAndTheDragonUpgrade | rite | Dash | Kits/Raigon | drill-only | 1 | 1 | 0 | 0 |
| Rook | BerserkAbility | ability | Channel | Kits/Rook | replay | 2 | 2 | 0 | 0 |
| Rook | BoulderTossAbility | ability | Throw | Kits/Rook | replay | 3 | 3 | 0 | 0 |
| Rook | CrushingBlowAbility | ability | Travel | Kits/Rook | replay | 2 | 2 | 0 | 0 |
| Rook | EatAbility | ability | Buff | Kits/Rook | replay | 4 | 4 | 0 | 0 |
| Rook | MeatBoltAbility | ability | Projectile | Kits/Rook | replay | 5 | 5 | 0 | 0 |
| Rook | PummelAbility | ability | Melee | Kits/Rook | replay | 3 | 3 | 0 | 0 |
| Rook | PummelSecondAbility | ability | Melee | Kits/Rook | replay | 3 | 3 | 0 | 0 |
| Rook | RushAbility | ability | Dash | Kits/Rook | replay | 2 | 2 | 0 | 0 |
| Rook | SmackAbility | ability | Melee | Kits/Rook | replay | 4 | 4 | 0 | 0 |
| Rook | TremorAbility | ability | Channel | - | drill-only | 3 | 3 | 0 | 0 |
| Rook | CragUpgrade | rite | Throw | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | CrumbleUpgrade | rite | Throw | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | CrushingLeapUpgrade | rite | Travel | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | EarthquakeUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Rook | EnduranceUpgrade | rite | Dash | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | FrenzyUpgrade | rite | Dash | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | GiantUpgrade | rite | Channel | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | MadnessUpgrade | rite | Channel | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | PummelRushUpgrade | rite | Melee | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | RagingBullUpgrade | rite | Dash | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | RookBounceUpgrade | rite | Dash | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | RookSmashUpgrade | rite | Travel | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | SquashUpgrade | rite | Travel | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | WarCryUpgrade | rite | Channel | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Rook | WeaponBreakUpgrade | rite | Travel | Kits/Rook | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | ChargedDefiledBladeAbility | ability | Melee | Kits/RuhKaan | replay | 4 | 4 | 0 | 0 |
| Ruh Kaan | ClawOfTheUndyingAbility | ability | Projectile | Kits/RuhKaan | drill-only | 6 | 6 | 0 | 0 |
| Ruh Kaan | ClawOfTheWickedAbility | ability | Projectile | Kits/RuhKaan | replay | 5 | 5 | 0 | 0 |
| Ruh Kaan | ConsumeAbility | ability | Channel | Kits/RuhKaan | replay | 2 | 2 | 0 | 0 |
| Ruh Kaan | DefiledBladeAbility | ability | Melee | Kits/RuhKaan | replay | 4 | 4 | 0 | 0 |
| Ruh Kaan | DefiledBladeSecondAbility | ability | Melee | Kits/RuhKaan | drill-only | 4 | 4 | 0 | 0 |
| Ruh Kaan | NetherVoidAbility | ability | Travel | Kits/RuhKaan | replay | 2 | 2 | 0 | 0 |
| Ruh Kaan | ReapingScytheAbility | ability | Channel | Kits/RuhKaan | drill-only | 4 | 4 | 0 | 0 |
| Ruh Kaan | ShadowBeastAbility | ability | Buff | - | drill-only | 3 | 3 | 0 | 0 |
| Ruh Kaan | ShadowBoltAbility | ability | Projectile | Kits/RuhKaan | replay | 4 | 4 | 0 | 0 |
| Ruh Kaan | SinisterStrikeAbility | ability | Travel | Kits/RuhKaan | replay | 2 | 2 | 0 | 0 |
| Ruh Kaan | AccumulateDarknessUpgrade | rite | Projectile | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | AfflictionUpgrade | rite | Projectile | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | AgonyUpgrade | rite | Projectile | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | ColdEmbraceUpgrade | rite | Projectile | Kits/RuhKaan | drill-only | 2 | 2 | 0 | 0 |
| Ruh Kaan | DeathGripUpgrade | rite | Projectile | Kits/RuhKaan | drill-only | 2 | 2 | 0 | 0 |
| Ruh Kaan | DemonicHuntUpgrade | rite | Travel | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | GorgeUpgrade | rite | Channel | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | GrimEdgeUpgrade | rite | Melee | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | HungerUpgrade | rite | Buff | - | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | LeechBladeUpgrade | rite | Melee | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | NetherBladeUpgrade | rite | Travel | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | NetherChainsUpgrade | rite | Travel | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | NightStalkerUpgrade | rite | Melee | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | ReaperUpgrade | rite | Melee | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | ShadowFuryUpgrade | rite | Channel | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | ShadowProwlUpgrade | rite | Buff | - | drill-only | 1 | 1 | 0 | 0 |
| Ruh Kaan | TenaciousDemonUpgrade | rite | Projectile | Kits/RuhKaan | drill-only | 2 | 2 | 0 | 0 |
| Ruh Kaan | WickedStrikeUpgrade | rite | Melee | Kits/RuhKaan | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | AscensionAbility | ability | Travel | Kits/ShenRao | drill-only | 2 | 2 | 0 | 0 |
| Shen Rao | DismissalAbility | ability | Channel | - | drill-only | 2 | 2 | 0 | 0 |
| Shen Rao | DominionAbility | ability | Area | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | DragonRoarAbility | ability | Throw | Kits/ShenRao | drill-only | 3 | 3 | 0 | 0 |
| Shen Rao | DragonStormAbility | ability | Buff | - | drill-only | 3 | 3 | 0 | 0 |
| Shen Rao | JetStreamAbility | ability | Projectile | Kits/ShenRao | drill-only | 5 | 5 | 0 | 0 |
| Shen Rao | ShockBlastAbility | ability | Projectile | Kits/ShenRao | drill-only | 4 | 4 | 0 | 0 |
| Shen Rao | SoaringThunderAbility | ability | Throw | Kits/ShenRao | drill-only | 4 | 4 | 0 | 0 |
| Shen Rao | StormBoltAbility | ability | Projectile | Kits/ShenRao | drill-only | 4 | 4 | 0 | 0 |
| Shen Rao | AbsorbtionUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | BoomingVoiceUpgrade | rite | Projectile | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | DauntUpgrade | rite | Projectile | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | DragonForceUpgrade | rite | Projectile | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | EffortlessDefenseUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | EntertainmentUpgrade | rite | Projectile | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | EyewallUpgrade | rite | Projectile | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | GrandArrivalUpgrade | rite | Travel | - | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | HeavenlyGraceUpgrade | rite | Travel | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | JudgementUpgrade | rite | Throw | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | MagnitudeUpgrade | rite | Throw | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | MajestyUpgrade | rite | Area | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | OverruleUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | PuppeteerUpgrade | rite | Generic | - | drill-only | 1 | 0 | 0 | 1 |
| Shen Rao | RegalAuraUpgrade | rite | Throw | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | RelocateUpgrade | rite | Travel | Kits/ShenRao | drill-only | 1 | 0 | 0 | 1 |
| Shen Rao | RetortUpgrade | rite | Channel | - | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | SacredPearlsUpgrade | rite | Buff | - | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | SphereOfInfluenceUpgrade | rite | Area | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | SubdueUpgrade | rite | Travel | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shen Rao | UntouchableUpgrade | rite | Area | Kits/ShenRao | drill-only | 1 | 1 | 0 | 0 |
| Shifu | FleetfootAbility | ability | Buff | Kits/Shifu | replay | 3 | 3 | 0 | 0 |
| Shifu | HarpoonAbility | ability | Projectile | Kits/Shifu | drill-only | 7 | 7 | 0 | 0 |
| Shifu | ImpaleAbility | ability | Dash | Kits/Shifu | replay | 3 | 3 | 0 | 0 |
| Shifu | JavelinAbility | ability | Projectile | Kits/Shifu | replay | 6 | 6 | 0 | 0 |
| Shifu | KunjuAbility | ability | Channel | Kits/Shifu | replay | 4 | 4 | 0 | 0 |
| Shifu | SpearSlashAbility | ability | Melee | Kits/Shifu | replay | 4 | 4 | 0 | 0 |
| Shifu | SpearSlashSecondAbility | ability | Melee | Kits/Shifu | replay | 4 | 4 | 0 | 0 |
| Shifu | SpearSlingerJavelinAbility | ability | Projectile | Kits/Shifu | drill-only | 6 | 0 | 0 | 6 |
| Shifu | TempestRushAbility | ability | Buff | Kits/Shifu | drill-only | 5 | 5 | 0 | 0 |
| Shifu | TendonSwingAbility | ability | Melee | Kits/Shifu | replay | 4 | 4 | 0 | 0 |
| Shifu | WhirlwindAbility | ability | Channel | Kits/Shifu | replay | 4 | 4 | 0 | 0 |
| Shifu | CeremonialSpearUpgrade | rite | Dash | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | DirtyTricksUpgrade | rite | Projectile | Kits/Shifu | drill-only | 2 | 2 | 0 | 0 |
| Shifu | FerociousStanceUpgrade | rite | Channel | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | JavelinMasterUpgrade | rite | Projectile | Kits/Shifu | drill-only | 2 | 2 | 0 | 0 |
| Shifu | MantraUpgrade | rite | Channel | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | MeditationUpgrade | rite | Buff | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | PoisedToStrikeUpgrade | rite | Channel | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | ReadiedBladeUpgrade | rite | Melee | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | ReadiedOffenseUpgrade | rite | Buff | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | SkewerUpgrade | rite | Dash | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | SpearDanceUpgrade | rite | Channel | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | SpearLungeUpgrade | rite | Dash | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | SpearSlingerUpgrade | rite | Projectile | Kits/Shifu | drill-only | 2 | 0 | 0 | 2 |
| Shifu | SwiftFeetUpgrade | rite | Buff | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | TheSpearIsTheWayUpgrade | rite | Buff | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | ThrustUpgrade | rite | Dash | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Shifu | WhirlingBladeUpgrade | rite | Melee | Kits/Shifu | drill-only | 1 | 1 | 0 | 0 |
| Sirius | AstralBeamAbility | ability | Channel | Kits/Sirius | replay | 3 | 3 | 0 | 0 |
| Sirius | CelestialRiftAbility | ability | Travel | Kits/Sirius | drill-only | 3 | 3 | 0 | 0 |
| Sirius | CelestialSplitAbility | ability | Travel | Kits/Sirius | drill-only | 2 | 2 | 0 | 0 |
| Sirius | CrescentGaleAbility | ability | Projectile | Kits/Sirius | replay | 5 | 5 | 0 | 0 |
| Sirius | CrescentStrikeAbility | ability | Melee | Kits/Sirius | replay | 3 | 3 | 0 | 0 |
| Sirius | CrescentStrikeChargedAbility | ability | Melee | Kits/Sirius | replay | 3 | 3 | 0 | 0 |
| Sirius | CrescentStrikeSecondAbility | ability | Melee | Kits/Sirius | replay | 3 | 3 | 0 | 0 |
| Sirius | LunarStrikeAbility | ability | Throw | Kits/Sirius | replay | 4 | 4 | 0 | 0 |
| Sirius | PrismaticStrikeAbility | ability | Dash | - | replay | 2 | 2 | 0 | 0 |
| Sirius | SunlightAbility | ability | Throw | Kits/Sirius | replay | 1 | 1 | 0 | 0 |
| Sirius | SunriseAbility | ability | Channel | Kits/Sirius | replay | 2 | 2 | 0 | 0 |
| Sirius | CelestialCycleUpgrade | rite | Dash | - | replay | 1 | 1 | 0 | 0 |
| Sirius | CosmicReachUpgrade | rite | Travel | Kits/Sirius | replay | 1 | 1 | 0 | 0 |
| Sirius | CripplingSlashUpgrade | rite | Melee | Kits/Sirius | drill-only | 1 | 1 | 0 | 0 |
| Sirius | DaybreakUpgrade | rite | Travel | Kits/Sirius | drill-only | 1 | 1 | 0 | 0 |
| Sirius | DebilitatingSlashUpgrade | rite | Melee | Kits/Sirius | drill-only | 1 | 1 | 0 | 0 |
| Sirius | GravityUpgrade | rite | Channel | Kits/Sirius | replay | 1 | 1 | 0 | 0 |
| Sirius | IlluminationUpgrade | rite | Channel | Kits/Sirius | drill-only | 1 | 1 | 0 | 0 |
| Sirius | LethalSlashUpgrade | rite | Melee | Kits/Sirius | drill-only | 1 | 1 | 0 | 0 |
| Sirius | LunarChargeUpgrade | rite | Throw | Kits/Sirius | drill-only | 2 | 2 | 0 | 0 |
| Sirius | LunaticUpgrade | rite | Throw | Kits/Sirius | replay | 2 | 2 | 0 | 0 |
| Sirius | MoonlightUpgrade | rite | Throw | Kits/Sirius | drill-only | 2 | 2 | 0 | 0 |
| Sirius | MoonStoneUpgrade | rite | Throw | Kits/Sirius | drill-only | 2 | 2 | 0 | 0 |
| Sirius | OrbitNewUpgrade | rite | Travel | Kits/Sirius | drill-only | 1 | 1 | 0 | 0 |
| Sirius | RadianceUpgrade | rite | Throw | Kits/Sirius | drill-only | 1 | 1 | 0 | 0 |
| Sirius | SarosCycleUpgrade | rite | Melee | Kits/Sirius | drill-only | 1 | 1 | 0 | 0 |
| Sirius | SarosSlashUpgrade | rite | Melee | Kits/Sirius | drill-only | 1 | 1 | 0 | 0 |
| Sirius | SunBathUpgrade | rite | Throw | Kits/Sirius | drill-only | 1 | 1 | 0 | 0 |
| Sirius | SunScreenUpgrade | rite | Channel | Kits/Sirius | drill-only | 1 | 1 | 0 | 0 |
| Sirius | SunwellUpgrade | rite | Travel | Kits/Sirius | replay | 1 | 1 | 0 | 0 |
| Taya | CompanionCallAbility | ability | Throw | - | replay | 4 | 4 | 0 | 0 |
| Taya | HasteAbility | ability | Buff | Kits/Taya | replay | 2 | 2 | 0 | 0 |
| Taya | RazorBoomerangAbility | ability | Projectile:Curve | Kits/Taya | replay | 3 | 3 | 0 | 0 |
| Taya | SpinningBoomerangAbility | ability | Projectile:Curve | Kits/Taya | replay | 4 | 4 | 0 | 0 |
| Taya | TornadoAbility | ability | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Taya | WindBombAbility | ability | Throw | Kits/Taya | replay | 3 | 3 | 0 | 0 |
| Taya | WindStrikeAbility | ability | Buff | Kits/Taya | replay | 2 | 2 | 0 | 0 |
| Taya | XStrikeAbility | ability | Generic | - | drill-only | 3 | 3 | 0 | 0 |
| Taya | ZephyrAbility | ability | Travel | - | drill-only | 3 | 3 | 0 | 0 |
| Taya | BreathOfAirUpgrade | rite | Projectile:Curve | Kits/Taya | drill-only | 1 | 1 | 0 | 0 |
| Taya | ColdWindUpgrade | rite | Projectile:Curve | Kits/Taya | drill-only | 1 | 1 | 0 | 0 |
| Taya | CrossCutUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Taya | CycloneUpgrade | rite | Buff | Kits/Taya | drill-only | 1 | 1 | 0 | 0 |
| Taya | GaleUpgrade | rite | Buff | Kits/Taya | drill-only | 1 | 1 | 0 | 0 |
| Taya | HeavyBoomerangsUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Taya | SurpriseAttackUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Taya | TailwindUpgrade | rite | Buff | Kits/Taya | drill-only | 1 | 1 | 0 | 0 |
| Taya | ThrowingTechniqueUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Taya | TornadoBoomerangUpgrade | rite | Projectile:Curve | Kits/Taya | drill-only | 2 | 2 | 0 | 0 |
| Taya | TrackingUpgrade | rite | Throw | - | drill-only | 1 | 1 | 0 | 0 |
| Taya | TurbulentStrikeUpgrade | rite | Buff | Kits/Taya | drill-only | 1 | 1 | 0 | 0 |
| Taya | VortexUpgrade | rite | Throw | Kits/Taya | drill-only | 1 | 1 | 0 | 0 |
| Taya | WindFuryUpgrade | rite | Buff | Kits/Taya | drill-only | 1 | 1 | 0 | 0 |
| Taya | WindShieldUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Taya | WindStreamUpgrade | rite | Throw | Kits/Taya | drill-only | 1 | 1 | 0 | 0 |
| Thorn | BarbedHuskAbility | ability | Generic | - | drill-only | 4 | 4 | 0 | 0 |
| Thorn | BurrowAlternateAbility | ability | Buff | Kits/Thorn | replay | 3 | 3 | 0 | 0 |
| Thorn | DeadRootsAbility | ability | Travel | Kits/Thorn | replay | 4 | 4 | 0 | 0 |
| Thorn | DireThornsAbility | ability | Channel | Kits/Thorn | replay | 3 | 3 | 0 | 0 |
| Thorn | EntanglingRootsAbility | ability | Projectile | Kits/Thorn | replay | 5 | 5 | 0 | 0 |
| Thorn | EvilClutchAbility | ability | Generic | Kits/Thorn | replay | 4 | 4 | 0 | 0 |
| Thorn | RootClawAbility | ability | Melee | Kits/Thorn | replay | 4 | 4 | 0 | 0 |
| Thorn | RootClawSecondAbility | ability | Melee | Kits/Thorn | replay | 4 | 4 | 0 | 0 |
| Thorn | RootClawThirdAbility | ability | Melee | Kits/Thorn | replay | 5 | 5 | 0 | 0 |
| Thorn | RootNetworkAbility | ability | Travel | Kits/Thorn | replay | 4 | 4 | 0 | 0 |
| Thorn | ThornBarrageAbility | ability | Channel | Kits/Thorn | drill-only | 4 | 4 | 0 | 0 |
| Thorn | UnburrowAlternateAbility | ability | Generic | - | drill-only | 4 | 4 | 0 | 0 |
| Thorn | AcupunctureUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Thorn | BrambleScrambleUpgrade | rite | Travel | Kits/Thorn | drill-only | 1 | 1 | 0 | 0 |
| Thorn | BranchOutUpgrade | rite | Melee | Kits/Thorn | drill-only | 1 | 1 | 0 | 0 |
| Thorn | CreepingRootsUpgrade | rite | Projectile | Kits/Thorn | drill-only | 1 | 1 | 0 | 0 |
| Thorn | FearsomeUprootalUpgrade | rite | Buff | Kits/Thorn | drill-only | 1 | 1 | 0 | 0 |
| Thorn | HamstringBriarsUpgrade | rite | Channel | Kits/Thorn | drill-only | 1 | 1 | 0 | 0 |
| Thorn | LurkerUpgrade | rite | Buff | Kits/Thorn | replay | 1 | 1 | 0 | 0 |
| Thorn | NeurotoxinUpgrade | rite | Channel | Kits/Thorn | drill-only | 1 | 1 | 0 | 0 |
| Thorn | NoEscapeUpgrade | rite | Travel | Kits/Thorn | replay | 1 | 1 | 0 | 0 |
| Thorn | ParasiticStemsUpgrade | rite | Channel | Kits/Thorn | drill-only | 1 | 1 | 0 | 0 |
| Thorn | RegrowthUpgrade | rite | Melee | Kits/Thorn | drill-only | 1 | 1 | 0 | 0 |
| Thorn | SinisterSapUpgrade | rite | Projectile | Kits/Thorn | replay | 1 | 1 | 0 | 0 |
| Thorn | StranglingGraspUpgrade | rite | Generic | Kits/Thorn | replay | 1 | 1 | 0 | 0 |
| Thorn | SubterraneanUpgrade | rite | Buff | Kits/Thorn | drill-only | 1 | 1 | 0 | 0 |
| Thorn | TreacherousRootsUpgrade | rite | Buff | Kits/Thorn | drill-only | 1 | 1 | 0 | 0 |
| Thorn | WhiplashUpgrade | rite | Buff | Kits/Thorn | replay | 1 | 1 | 0 | 0 |
| Ulric | AegisOfValorAbility | ability | Projectile:Curve | Kits/Ulric | replay | 4 | 4 | 0 | 0 |
| Ulric | CrusadeAbility | ability | Dash | Kits/Ulric | replay | 4 | 4 | 0 | 0 |
| Ulric | DivineShieldAbility | ability | Channel | Kits/Ulric | replay | 2 | 2 | 0 | 0 |
| Ulric | HammerOfJusticeAbility | ability | Melee | Kits/Ulric | replay | 3 | 3 | 0 | 0 |
| Ulric | HammerOfJusticeChargedAbility | ability | Melee | Kits/Ulric | replay | 3 | 3 | 0 | 0 |
| Ulric | HammerOfJusticeSecondAbility | ability | Melee | Kits/Ulric | replay | 3 | 3 | 0 | 0 |
| Ulric | HolyLightAbility | ability | Throw | Kits/Ulric | replay | 1 | 1 | 0 | 0 |
| Ulric | InterveneAbility | ability | Dash | Kits/Ulric | replay | 3 | 3 | 0 | 0 |
| Ulric | LawBringerAbility | ability | Travel | Kits/Ulric | replay | 2 | 2 | 0 | 0 |
| Ulric | SanctuaryAbility | ability | PBAoE | Kits/Ulric | replay | 2 | 2 | 0 | 0 |
| Ulric | SmiteAbility | ability | Buff | Kits/Ulric | replay | 2 | 2 | 0 | 0 |
| Ulric | AegisOfPowerUpgrade | rite | Projectile:Curve | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Ulric | CleaveUpgrade | rite | Melee | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Ulric | DevotionUpgrade | rite | Throw | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Ulric | DivineAbundanceUpgrade | rite | Throw | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Ulric | DivineProtectionNewUpgrade | rite | Dash | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Ulric | DivineProtectionUpgrade | rite | Dash | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Ulric | EnchantedWeaponUpgrade | rite | Melee | Kits/Ulric | replay | 1 | 1 | 0 | 0 |
| Ulric | FaithUpgrade | rite | Throw | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Ulric | HaloUpgrade | rite | Buff | Kits/Ulric | replay | 1 | 1 | 0 | 0 |
| Ulric | HolyFireUpgrade | rite | Buff | Kits/Ulric | replay | 1 | 1 | 0 | 0 |
| Ulric | HolyShacklesUpgrade | rite | Buff | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Ulric | InitiationUpgrade | rite | Dash | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Ulric | LightsEmbraceUpgrade | rite | Channel | Kits/Ulric | replay | 1 | 1 | 0 | 0 |
| Ulric | PenitenceUpgrade | rite | Dash | Kits/Ulric | replay | 1 | 1 | 0 | 0 |
| Ulric | RadiantShieldUpgrade | rite | Channel | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Ulric | RighteousnessUpgrade | rite | Channel | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Ulric | VindicatorUpgrade | rite | Travel | Kits/Ulric | drill-only | 1 | 1 | 0 | 0 |
| Varesh | CrushAbility | ability | Throw | Kits/Varesh | replay | 6 | 6 | 0 | 0 |
| Varesh | HandOfCorruptionAbility | ability | Projectile | Kits/Varesh | replay | 4 | 4 | 0 | 0 |
| Varesh | HandOfJudgementAbility | ability | Projectile | Kits/Varesh | replay | 4 | 4 | 0 | 0 |
| Varesh | HandOfPunishmentAbility | ability | Projectile | Kits/Varesh | replay | 6 | 6 | 0 | 0 |
| Varesh | InhibitorsGuardAbility | ability | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Varesh | KineticEnergyAbility | ability | Travel | Kits/Varesh | replay | 2 | 2 | 0 | 0 |
| Varesh | PowersCombinedAbility | ability | Travel | Kits/Varesh | replay | 5 | 5 | 0 | 0 |
| Varesh | ShatterAbility | ability | Throw | Kits/Varesh | replay | 5 | 5 | 0 | 0 |
| Varesh | WujuReformAbility | ability | Channel | Kits/Varesh | replay | 2 | 2 | 0 | 0 |
| Varesh | AbsolutePowerUpgrade | rite | Travel | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | CelerityUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Varesh | DevastationUpgrade | rite | Projectile | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | FervorUpgrade | rite | Projectile | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | FractureUpgrade | rite | Throw | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | InhibitorUpgrade | rite | Throw | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | KineticCorruptionUpgrade | rite | Travel | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | LawBenderUpgrade | rite | Throw | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | MuteUpgrade | rite | Projectile | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | PerpetuityUpgrade | rite | Projectile | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | ReturnUpgrade | rite | Channel | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | RuinUpgrade | rite | Channel | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | SynergyUpgrade | rite | Projectile | Kits/Varesh | drill-only | 1 | 1 | 0 | 0 |
| Varesh | WonderUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Varesh | ZealNewUpgrade | rite | Generic | - | drill-only | 1 | 1 | 0 | 0 |
| Zander | GrandConjurationAbility | ability | Projectile | Kits/Zander | replay | 5 | 5 | 0 | 0 |
| Zander | MindgameAbility | ability | Throw | Kits/Zander | drill-only | 4 | 4 | 0 | 0 |
| Zander | MirrorImageAbility | ability | Travel | Kits/Zander | replay | 2 | 2 | 0 | 0 |
| Zander | PortalAbility | ability | Throw | Kits/Zander | replay | 3 | 3 | 0 | 0 |
| Zander | RabbitFormAbility | ability | Buff | Kits/Zander | replay | 2 | 2 | 0 | 0 |
| Zander | SheepTrickAbility | ability | Throw | Kits/Zander | replay | 4 | 4 | 0 | 0 |
| Zander | SpotlightAbility | ability | Throw | - | drill-only | 4 | 4 | 0 | 0 |
| Zander | ThePrestigeAbility | ability | Throw | Kits/Zander | replay | 4 | 4 | 0 | 0 |
| Zander | TrickShotAbility | ability | Generic | Kits/Zander | replay | 1 | 1 | 0 | 0 |
| Zander | AceUpTheSleeveUpgrade | rite | Projectile | Kits/Zander | drill-only | 2 | 2 | 0 | 0 |
| Zander | ArcaneShenanigansUpgrade | rite | Projectile | Kits/Zander | replay | 2 | 2 | 0 | 0 |
| Zander | AroundTheWorldUpgrade | rite | Throw | Kits/Zander | drill-only | 1 | 1 | 0 | 0 |
| Zander | AwestruckUpgrade | rite | Projectile | Kits/Zander | drill-only | 2 | 2 | 0 | 0 |
| Zander | BunnyHopUpgrade | rite | Dash | - | drill-only | 1 | 1 | 0 | 0 |
| Zander | HeartRestorationUpgrade | rite | Generic | Kits/Zander | drill-only | 1 | 1 | 0 | 0 |
| Zander | LastingFormUpgrade | rite | Throw | Kits/Zander | drill-only | 2 | 2 | 0 | 0 |
| Zander | LateToTheShowUpgrade | rite | Throw | Kits/Zander | drill-only | 1 | 1 | 0 | 0 |
| Zander | LeadAstrayUpgrade | rite | Throw | Kits/Zander | replay | 2 | 2 | 0 | 0 |
| Zander | PhantasmagoriaUpgrade | rite | Travel | Kits/Zander | drill-only | 1 | 1 | 0 | 0 |
| Zander | PoofUpgrade | rite | Travel | Kits/Zander | replay | 1 | 1 | 0 | 0 |
| Zander | ShowdownUpgrade | rite | Throw | Kits/Zander | replay | 1 | 1 | 0 | 0 |
| Zander | StackedDeckUpgrade | rite | Travel | Kits/Zander | replay | 1 | 1 | 0 | 0 |
| Zander | TheBigStageUpgrade | rite | Throw | Kits/Zander | drill-only | 2 | 2 | 0 | 0 |
| Zander | ThreeOfAKindUpgrade | rite | Throw | Kits/Zander | drill-only | 1 | 1 | 0 | 0 |
| Zander | TransformationSicknessUpgrade | rite | Throw | Kits/Zander | drill-only | 2 | 2 | 0 | 0 |

## Coverage: replay evidence vs drill-only

| champion | ability items (replay / drill-only) | rites (replay / drill-only) | drill pass / fail / unknown |
| --- | --- | --- | --- |
| Alysia | 10 / 0 | 5 / 12 | 51 / 0 / 0 |
| Ashka | 8 / 2 | 3 / 14 | 50 / 0 / 0 |
| Bakko | 9 / 1 | 0 / 16 | 52 / 0 / 0 |
| Blossom | 5 / 5 | 0 / 16 | 48 / 0 / 0 |
| Croak | 9 / 3 | 0 / 19 | 56 / 0 / 0 |
| Destiny | 7 / 2 | 0 / 19 | 52 / 0 / 0 |
| Ezmo | 6 / 4 | 0 / 16 | 48 / 0 / 0 |
| Freya | 11 / 0 | 5 / 11 | 65 / 0 / 0 |
| Iva | 6 / 3 | 0 / 17 | 42 / 0 / 0 |
| Jade | 9 / 1 | 0 / 17 | 56 / 0 / 0 |
| Jamila | 11 / 1 | 0 / 20 | 61 / 0 / 2 |
| Jumong | 5 / 7 | 0 / 15 | 58 / 0 / 12 |
| Lucie | 8 / 1 | 5 / 12 | 47 / 0 / 0 |
| Oldur | 7 / 3 | 0 / 17 | 47 / 0 / 0 |
| Pearl | 4 / 5 | 0 / 14 | 50 / 0 / 0 |
| Pestilus | 5 / 4 | 0 / 17 | 55 / 0 / 0 |
| Poloma | 10 / 1 | 5 / 12 | 61 / 0 / 0 |
| Raigon | 8 / 2 | 5 / 10 | 52 / 0 / 1 |
| Rook | 9 / 1 | 0 / 15 | 46 / 0 / 0 |
| Ruh Kaan | 7 / 4 | 0 / 18 | 61 / 0 / 0 |
| Shen Rao | 0 / 9 | 0 / 21 | 47 / 0 / 2 |
| Shifu | 8 / 3 | 0 / 17 | 62 / 0 / 8 |
| Sirius | 9 / 2 | 5 / 14 | 54 / 0 / 0 |
| Taya | 6 / 3 | 0 / 16 | 42 / 0 / 0 |
| Thorn | 9 / 3 | 5 / 11 | 64 / 0 / 0 |
| Ulric | 11 / 0 | 5 / 12 | 46 / 0 / 0 |
| Varesh | 8 / 1 | 0 / 15 | 50 / 0 / 0 |
| Zander | 7 / 2 | 5 / 11 | 52 / 0 / 0 |

## Failures (first divergence)

## Live drill plan (not run)

`Data host - live drill plan.json` lists 1500 scenarios with per-seat goals and scripted inputs (age in ticks, `InputFlags.Ability<slot>`, EX, aim direction and length) for the native-client harness in `work/arena-native/mixed-test`. To run later (needs the game clients, so not done here):

1. Stage the live host with the sim bridge: `build_data_host.ps1`, then start the host with `DATAHOST_MODE=sim` (Host/HostSim.cs: MatchSim owns champions, casts, objects, buffs, vitals).
2. Build an observer with `mixed-test/build_observer.py`; add a `-mixedDrillPlan <path> -mixedDrillId <id>` switch to `MixedObserver.MixedInput` that, for the caster seat, walks to `goal`, faces `face`, and at `ageTicks` sets `InputFlags.Ability<slot>` (EX binding when `ex`) with `AimDirection`/`AimLength`; target seats walk to their goal and send no input.
3. `run_mixed.py 4 --roster <caster>,<target>,... --host <staged host> --observer <observer>` per scenario group (one champion per run, scenarios back to back with a reset between), with the drill-plan arguments passed through.
4. Score from the client replays: decode with `RoundTripTest`/`ReplayReader` and compare the `expect` list of each drill (release tick, cast object spawn, hit, damage/heal deltas, buff durations, removals) exactly as `DrillRunner` does offline. Energy/Rage/buff preconditions need a host seed hook in `DATAHOST_MODE=sim` (or an earn phase before the drill).

## Matrix log

- site -8,0; wall site -14,5 wall at +3.69
- Alysia (FrostMage): 10 ability items, 17 rites, 51 scenarios
- Ashka (Igniter): 10 ability items, 17 rites, 50 scenarios
- Bakko (Vanguard): 10 ability items, 16 rites, 52 scenarios
- Blossom (Druid): 10 ability items, 16 rites, 48 scenarios
- Croak (Ranid): 12 ability items, 19 rites, 56 scenarios
- Destiny (MetalWarden): 9 ability items, 19 rites, 52 scenarios
- Ezmo (Stormcaller): 10 ability items, 16 rites, 48 scenarios
- Freya (Ravener): 11 ability items, 16 rites, 65 scenarios
- Iva (Engineer): 9 ability items, 17 rites, 42 scenarios
- Jade (Gunner): 10 ability items, 17 rites, 56 scenarios
- Jamila (Stalker): 12 ability items, 20 rites, 63 scenarios
- Jumong (Seeker): 12 ability items, 15 rites, 70 scenarios
- Lucie (Alchemist): 9 ability items, 17 rites, 47 scenarios
- Oldur (Herald): 10 ability items, 17 rites, 47 scenarios
- Pearl (Inquisitor): 9 ability items, 14 rites, 50 scenarios
- Pestilus (BloodPriest): 9 ability items, 17 rites, 55 scenarios
- Poloma (Psychopomp): 11 ability items, 17 rites, 61 scenarios
- Raigon (Swordmaster): 10 ability items, 15 rites, 53 scenarios
- Rook (Glutton): 10 ability items, 15 rites, 46 scenarios
- Ruh Kaan (Harbinger): 11 ability items, 18 rites, 61 scenarios
- Shen Rao (DragonLord): 9 ability items, 21 rites, 49 scenarios
- Shifu (Spearmaster): 11 ability items, 17 rites, 70 scenarios
- Sirius (Astronomer): 11 ability items, 19 rites, 54 scenarios
- Taya (Nomad): 9 ability items, 16 rites, 42 scenarios
- Thorn (Thorn): 12 ability items, 16 rites, 64 scenarios
- Ulric (Paladin): 11 ability items, 17 rites, 46 scenarios
- Varesh (Inhibitor): 9 ability items, 15 rites, 50 scenarios
- Zander (MirrorMage): 9 ability items, 16 rites, 52 scenarios
