| constant | type | default | non-default / 416 | rule | common non-default values (count) |
|---|---|---|---:|---|---|
| EnergyCost | Float | 0 | 120 | R10 energy | 25 (88), 100 (29), 50 (3) |
| EXAbility | GameObjectTypeId | 0 | 85 | R10 energy | 1333545630 (4), 1082960778 (4), 1448095591 (4), 1783636229 (3) |
| EXSharedCooldown | Bool | True | 62 | R10 energy | False (62) |
| IsUltimateFamilyAbility | Bool | False | 42 | R10 energy | True (42) |
| IsUltimateAbility | Bool | False | 30 | R10 energy | True (30) |
| SubtractEnergy | Bool | True | 9 | R10 energy | False (9) |
| IsOut | Bool | False | 159 | R11 side effects | True (159) |
| IsHeavyAbility | Bool | False | 57 | R11 side effects | True (57) |
| BreaksStealth | Bool | True | 31 | R11 side effects | False (31) |
| UseBlessings | Bool | False | 9 | R11 side effects | True (9) |
| IsMountedAbility | Bool | False | 2 | R11 side effects | True (2) |
| IsUpgradeAbility | Bool | False | 1 | R11 side effects | True (1) |
| CanBeSpellBlocked | Bool | True | 0 | R11 side effects |  |
| Dismounts | Bool | True | 0 | R11 side effects |  |
| IsConsumableAbility | Bool | False | 0 | R11 side effects |  |
| IsLimitBreakAbility | Bool | False | 0 | R11 side effects |  |
| SwapCost | Int | 0 | 0 | R11 side effects |  |
| MoveSpeedFractionCasting | Float | 0 | 291 | R12 movement | 1 (68), 0.5 (35), 0.8 (34), 0.6 (31) |
| CanMoveWhileCasting | Bool | False | 274 | R12 movement | True (274) |
| MoveSpeedFractionDuration | Float | 0 | 189 | R12 movement | 0.3 (45), 0.2 (39), 0.4 (38), 0.35 (14) |
| MoveSpeedFractionInDuration | Float | 0.2 | 134 | R12 movement | 0.3 (52), 0.1 (44), 0.15 (11), 0 (9) |
| MoveSpeedFractionOutDuration | Float | 0.2 | 118 | R12 movement | 0.3 (47), 0.1 (34), 0 (14), 0.4 (7) |
| MoveOptions | EnumValue | -1093729460 4 | 48 | R12 movement | -1093729460 12 (33), -1093729460 2 (10), -1093729460 0 (5) |
| CanMoveWhilePostCasting | Bool | (none) | 1 | R12 movement | False (1) |
| MoveSpeedFractionPostCasting | Float | (none) | 1 | R12 movement | 0.5 (1) |
| StopCloseToEnemies | Bool | False | 61 | R13 aim | True (61) |
| StopConeAngle | Float | 120 | 61 | R13 aim | 45 (61) |
| StopDistance | Float | 0.2 | 61 | R13 aim | 0.25 (61) |
| LockRotationDuringCast | Bool | False | 0 | R13 aim |  |
| StopDistanceIncludeOwnerRadius | Bool | True | 0 | R13 aim |  |
| Priority | Int | 0 | 302 | R14 interrupt | 1 (97), 4 (90), 3 (66), 2 (31) |
| InterruptChanneling | Bool | False | 171 | R14 interrupt | True (171) |
| InterruptLowerPrio | Bool | False | 152 | R14 interrupt | True (152) |
| IgnoreInterruptType | EnumValue | -36889184 0 | 30 | R14 interrupt | -36889184 8 (20), -36889184 9 (9), -36889184 1 (1) |
| CanInterruptOnMove | Bool | False | 10 | R14 interrupt | True (10) |
| IgnoreInterrupted | Bool | False | 6 | R14 interrupt | True (6) |
| InterruptCooldown | Float | 1 | 4 | R14 interrupt | 0 (4) |
| InterruptOnMove | Bool | (none) | 2 | R14 interrupt | False (2) |
| AlwaysInterruptOnMove | Bool | False | 0 | R14 interrupt |  |
| DefaultInterrupt | EnumValue | -36889184 4 | 0 | R14 interrupt |  |
| InterruptOnDamage | Bool | False | 0 | R14 interrupt |  |
| InterruptedByAnything | Bool | False | 0 | R14 interrupt |  |
| SelfInterrupt | EnumValue | -36889184 8 | 0 | R14 interrupt |  |
| CastObject | GameObjectTypeId | 0 | 416 | R2 windup | 838548292 (3), 1287632814 (2), 2123050976 (2), 930103120 (2) |
| CastTime | Float | 1 | 410 | R2 windup | 0.1 (134), 0.3 (48), 0.2 (42), 0.4 (38) |
| PostCastTime | Float | 0.2 | 261 | R3 post-cast | 0.1 (86), 0.3 (62), 0.25 (25), 0.4 (23) |
| IgnorePostCasting | Bool | False | 143 | R3 post-cast | True (143) |
| CastMode | Int | 0 | 199 | R4 input | 2 (199) |
| ForceReleaseInputBetweenCast | Bool | True | 121 | R4 input | False (121) |
| ManualAbilityGroup | Int | 0 | 6 | R4 input | 1 (6) |
| MaxLatencyCompensation | Float | 0.15 | 0 | R4 input |  |
| WaitForServerCast | Bool | False | 0 | R4 input |  |
| Cooldown | Float | 10 | 392 | R5 cooldown | 0 (75), 8 (73), 1 (39), 9 (33) |
| MissCooldown | Float | (none) | 11 | R5 cooldown | 0.5 (11) |
| LevelBasedCooldown | GameValueList | (none) | 9 | R5 cooldown | 3|Float|4|Fl.. (2), 3|Float|9|Fl.. (2), 3|Float|14|F.. (2), 3|Float|8|Fl.. (1) |
| RealCooldown | Float | (none) | 1 | R5 cooldown | 9 (1) |
| IgnoreGlobalCooldown | Bool | False | 136 | R6 GCD | True (136) |
| GlobalCooldown | Float | 0.2 | 107 | R6 GCD | 0 (98), 0.1 (5), 0.3 (2), 0.4 (1) |
| AbilityResetTime | Float | 0 | 75 | R7 chain | 2 (24), 1.2 (13), 0.7 (12), 1 (11) |
| AbilityNext | GameObjectTypeId | 0 | 59 | R7 chain | 1183138650 (3), 771796668 (2), 900255186 (1), 1414514524 (1) |
| ChargeupAbility | Bool | False | 7 | R8 chargeup | True (7) |
| ChargeupMinTime | Float | 0 | 7 | R8 chargeup | 0.4 (4), 0.1 (2), 0.8 (1) |
| IsPrimaryChargedAbility | Bool | False | 1 | R8 chargeup | True (1) |
| ChargeupManualRelease | Bool | False | 0 | R8 chargeup |  |
| MaxCharges | Int | 0 | 11 | R9 charges | 3 (6), 2 (5) |
| UpdateChargesWhileCast | Bool | False | 6 | R9 charges | True (6) |
| ConsumableCharges | Int | 3 | 0 | R9 charges |  |
| HideCastBar | Bool | False | 108 | presentation | True (108) |
| DamageEffectType | EnumValue | 1760208226 0 | 252 | unmapped | 1760208226 10 (61), 1760208226 30 (42), 1760208226 31 (40), 1760208226 11 (31) |
| AimPreviewTypeId | GameObjectTypeId | 0 | 248 | unmapped | 1542970669 (64), 65234809 (45), 1657645143 (38), 1777979395 (15) |
| PlayVoice | Bool | True | 87 | unmapped | False (87) |
| CooldownSCTDelay | Float | 0.5 | 50 | unmapped | 1.5 (21), 1 (16), 0.8 (6), 2 (6) |
| AimPreviewCastObjectOverride | GameObjectTypeId | 0 | 44 | unmapped | 723695169 (2), 1118501513 (2), 1959257042 (2), 2136337560 (2) |
| FFAOverrideAbilityTypeLevel | GameObjectTypeId | (none) | 42 | unmapped | 2031258179 (4), 1973670146 (3), 1007578494 (3), 1643112648 (2) |
| DamageEffectTypeSecondary | EnumValue | 1760208226 0 | 34 | unmapped | 0 0 (12), 1760208226 30 (11), 1760208226 11 (5), 1760208226 31 (4) |
| PlayVoiceInPostCast | Bool | True | 27 | unmapped | False (27) |
| ResistanceType | EnumValue | -1249214942 0 | 25 | unmapped | -1249214942 1 (13), -1249214942 2 (12) |
| CooldownSCTFirstDelay | Float | 1 | 24 | unmapped | 1.5 (21), 2 (3) |
| AbilityTags | EnumValue | -740442811 0 | 13 | unmapped | -740442811 1 (12), -740442811 8 (1) |
| RotationSpeed | Float | (none) | 13 | unmapped | 30 (11), 7 (1), 10 (1) |
| VoiceOver | EnumValue | 0 0 | 8 | unmapped | 1398816542 93 (5), 1398816542 100 (1), 1398816542 19 (1), 1398816542 11 (1) |
| CastEffectAlly | EffectAsset | (none) | 6 | unmapped | 76bf8d69d4b8.. (2), 10a6e219f28c.. (2), ee65cdf58c3a.. (1), eca5f2e00fb6.. (1) |
| CastEffectEnemy | EffectAsset | (none) | 6 | unmapped | b551555c9c24.. (2), 10a6e219f28c.. (2), ee65cdf58c3a.. (1), eca5f2e00fb6.. (1) |
| StopPostCastAnimationAfterServerCast | Bool | False | 2 | unmapped | True (2) |
| CastAnimationIsLooping | Bool | False | 0 | unmapped |  |
| ConsumablePickupType | GameObjectTypeId | 0 | 0 | unmapped |  |
| HoverFlags | EnumValue | -1460607196 0 | 0 | unmapped |  |

Presentation-only constants (assets, voice, SCT, preview ids): CastEffect 237, CastAnimation 396, Description 416, Icon 416, PostCastAnimation 5, Icon_128 394, Name 416.
