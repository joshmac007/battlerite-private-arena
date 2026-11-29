# Illaoi windup balance study

Illaoi's three most frequent offensive windups were tuned against the installed Battlerite Arena build 25058153. The target was a readable first hit and a readable tell for the stronger spirit bolt. These are private-build timing decisions. Matchup win rates remain unmeasured.

| Illaoi ability | Previous | Revised | Stock comparison and reason |
| --- | ---: | ---: | --- |
| Idol Strike, 10 damage | 267 ms | 333 ms to contact | Rook's Pummel and Shifu's Spear Slash each deal 10 with a 350 ms cast. Bakko's War Axe deals 9 with a 350 ms cast. The extra two ticks give the idol time to travel through its windup. The next swing is still available after 500 ms. |
| Spirit Line, 8 damage plus a possible 8 from a separate spirit strike | 200 ms | 300 ms to launch | Thorn's Evil Clutch deals 12, casts in 300 ms and travels at 22 units/s. Jamila's Hook Shot deals 8, casts in 400 ms and travels at 24 units/s. Illaoi's projectile travels at 18 units/s. Her payoff requires another action. |
| Soul Claim, 12 damage plus a possible 12 from a separate spirit strike | 200 ms | 367 ms to launch | The stronger hook previously gave the same warning as Spirit Line. The two extra ticks beyond regular M2 and the second charge ring identify the 25-energy cast. |

### What the defender can do with the extra time

Each trial began at two units with the caster facing the defender. The defender walked straight out of melee range for M1 and perpendicular to the aim line for the bolts at four units per second. The same host simulation ran with the previous and revised windups. We tested every whole-tick movement start from 0 to 22 ticks after cast acceptance, plus a stationary control. A tick is 1/30 second.

| Ability | Latest movement start that avoided the old hit | Latest movement start that avoided the revised hit | Stationary damage, both builds |
| --- | ---: | ---: | ---: |
| Idol Strike | 3 ticks / 100 ms | 5 ticks / 167 ms | 10 |
| Spirit Line | 5 ticks / 167 ms | 8 ticks / 267 ms | 8 |
| Soul Claim | 5 ticks / 167 ms | 10 ticks / 333 ms | 12 |

These are movement deadlines for one position and direction. Screen latency and player reaction time use part of that budget. At the same range a stationary target is hit on the third projectile step, two ticks after launch. The separate spirit echo and any subsequent Vessel strike are conditional.

### Other abilities reviewed

| Interaction | Illaoi timing and effect | Stock reference and decision |
| --- | --- | --- |
| Crossing area warnings | Q deals 12 at 400 ms in one lane and 24 at 1,000 ms in the crossing lane. | Shen Rao's Dragon Roar also uses two distinct area hits of 12. Illaoi's larger second hit already has a terrain requirement, a locked lane and a full second of warning. Retained both beats. |
| Pull | Undertow deals 6 and pulls up to 1.5 units after a 500 ms ground warning. | Evil Clutch deals 12 and pulls up to 4 units after its cast and projectile travel. Undertow can cover more than one point in space and shows its destination early. Retained 500 ms. |
| Reactive guard | Stone Brace and Deep Brace activate on the accepted tick, absorb one eligible hit and counter six ticks after a catch. | Bakko's Bulwark has a 100 ms cast and can protect for 1.5 s. Illaoi's 800 ms window ends on the first catch. Preserved the responsive guard. |
| Mobility | Breaker Step deals 8 on the accepted host tick. A qualifying wall follow-up gets its own 400–500 ms warning. | Bakko's Shield Dash has a 200 ms cast, deals 12 and can stun at a wall. The immediate eight damage remains the clearest outstanding balance question. The defender cannot react to that initial hit once the host has accepted it. |
| Ultimate | Wake deals 20 in the inner disk at 500 ms and 20 in the outer ring at 1,100 ms. The spent center is safe from the second wave. | Rook's Tremor has a 100 ms activation followed by three distinct leaps with authored travel times of 600, 700 and 800 ms. The short cast value alone would understate its warning. Preserved Wake's two spatially distinct warnings. |

### Measurement method

Stock damage and cast settings came from the local gameplay data. The isolated stock model captures and arena footage show how the telegraphs read. A one-second authored anticipation clip on Bakko's War Axe is played as part of a 350 ms gameplay cast. An isolated clip's duration cannot timestamp a server hit. The Illaoi host reports cast acceptance, contact and spirit attachment at 30 Hz. The private client footage provides a separate check on what the players see.

The 60 fps native caster recordings were aligned at the first HUD flash. The fourth direct basic hit shortened Vesper's health bar after 283 ms in the previous film and 400 ms in the revised film. The first visible spirit marker appeared after 200 → 383 ms on regular M2 and 217 → 367 ms on EX M2. These are end-to-end observations of individual casts. Projectile travel, render cadence and replication affect the visible result. In particular, those two on-screen marker times are unsuitable for comparing the two bolts' intrinsic windups.

The strongest like-for-like screen comparison was regular M2 from the defender's camera at roughly two units. From the first substantial body-pose change to the first violet impact, the previous recording showed 13 video frames (217 ms) and the revised recording showed 18 (300 ms). The host measured 8 → 11 simulation ticks from cast to hit in those two takes. The screen measurement used the same thresholds on both 60 fps files: over 400 changed high-contrast pixels in the caster region, then over 120 violet impact pixels.
