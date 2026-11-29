# Battlerite offline simulator and extracted game data

The playable examples below run a custom simulation in a copy of Battlerite's executable. The extracted champion and ability records come from the game files. The Vesper and Lucie tests exercise the simulator's combat rules. Integration of a new champion with Battlerite's original Training and multiplayer modes is still open.

## Vesper, the Bellkeeper

Open **Play Vesper.cmd** to play the custom champion in the copied Training arena. Vesper has an original animated brass-and-jade model, three orbiting handbells and a four-ability kit. The local server tracks movement, Resonance marks, cooldowns and dummy health. The practice area is bounded, and the dummy is stationary.

| Input | Ability | Effect |
|---|---|---|
| WASD | Move | Reposition inside the practice area |
| Left click or 1 | Chime | Aim with the mouse or use 1 to aim at the dummy. A hit deals 8 and grants one Resonance mark |
| Space | Echo Step | Dash 5.5 units and leave an echo for 4 seconds. Hold a movement key to steer, or release the keys to dash toward the dummy |
| Q | Backbeat | Return to the echo. If the return path crosses the dummy, deal 12 and grant a mark |
| F or right click | Death Knell | Spend three marks to ring the target for 36 damage within 9 units |
| R / Esc | Reset / exit | Reset position, dummy, marks and cooldowns, or close the game |

**Practice combo:** From spawn, tap **1 → Space → Q → 1 → F**. Allow 0.45 seconds between the two Chimes. A clean combo leaves a fresh dummy at **36/100**. Marks last 9 seconds after the most recent marking hit. A new dash replaces the previous echo.

Edit **Vesper.json** to tune movement, damage, range, cooldowns and echo or mark duration. Relaunch Vesper to apply changes. The launcher and tuning file use the existing workspace copy of Battlerite.

## Lucie's two-ability example

The working example is **Lucie Training Bolt**. It uses the shipped primary-attack projectile as its data source. An editable damage override changes one hit from 12 to 17. The modified SKYNET server checks the aim and range, applies damage, and returns the dummy's health to the copied Battlerite client.

## Run or edit the example

1. Open `Play Offline Training.cmd`. **Space** fires the bolt at the dummy. **Q** throws a healing potion at it. Left-click aims the bolt manually. Right-click chooses the potion's landing point. **Esc** closes the session.
2. Edit `TrainingStrike.json` and relaunch to load changes. The example sets `Damage` to 17. An empty `overrides` object uses the extracted values. `Range` changes the server's reach check. `Speed` changes the travel time of the visible bolt. The player starts four units from the target.
3. To try another source ability, pick an ability ID in `Champion-abilities.json` whose linked cast object declares all three float constants. Use the **ability ID** for `abilityObjectId`. The launcher follows its `CastObject` reference.

4. Edit `HealingPotion.json` for the second slot. It follows Lucie's `Ability2` (1672526758) to `HealingPotion` (1559217305). Its direct fields are `HealAmount` 14, `Radius` 1.3, `Range` 10 and `Speed` 28. On a cast, SKYNET limits the landing point to the potion's range, checks the dummy's distance from that point and caps the heal at maximum health.

The offline mode uses one fixed player, one dummy, immediate server hit checks and visible projectiles. It implements the potion's direct heal. Retail cooldowns, poison and the separate healing buff are outside these two examples. Keep the outputs and work folders together so the launcher can find the lab.

## Choose the next change

For a balance change, edit one override and use the same input sequence before and after. For example, setting the potion's `HealAmount` to 8 should produce **100 → 83 → 91** for one bolt followed by one potion. Restore the empty overrides object to use the shipped heal.

For a new ability, pick a champion slot from `Champion-abilities.json`, follow its cast object in the database, and check the declared fields. A projectile using the bolt's three fields can reuse the damage slot. A ground-targeted direct heal using the potion's four fields can reuse the healing slot. Mechanics such as dashing, shields and damage over time need their own server behavior and an in-game test.

To build toward a custom champion, implement movement, then test multiple abilities on the same player with independent cooldowns. This makes it possible to evaluate a kit while moving around the arena.

## Follow Lucie's primary attack

| Record | Object ID | What to look for |
|---|---:|---|
| Lucie, internally `Alchemist` | 467463015 | `Ability1` references 417414898 |
| `ToxicBoltAbility` | 417414898 | `CastObject` references 1708536024. The record also declares `CastTime` 0.4 and `Cooldown` 0.55 |
| `ToxicBolt` | 1708536024 | `Damage` 12, `Range` 7.6, `Speed` 20, and references to the projectile, impact and miss effects |
| Standard arena dummy | 402645651 | Its `States` array defines `Health` and `MaxHealth`. The lab spawns it with both set to 100 |

`Champion-abilities.json` covers 28 named champion kits and 210 explicitly assigned slot references. Slot labels are the game's internal names. Base types, variations, other character records, and additional abilities are preserved in the full database.

## Query the data

Open `Battlerite-gameplay.sqlite` in a SQLite reader. The `objects` table holds all 7,967 decoded gameplay definitions in `definition_json`. Each row keeps the original states, constants, creation rules, base types and other fields present in that source record. The `constants` table makes the directly declared values searchable. Values retain the source representation and the `type` column gives their declared type.

This query resolves the projectile effects to names and local Unity bundles. The bundle paths are relative to the copied game's `bundles` folder.

```sql
SELECT c.name AS field, a.name AS asset, a.bundle
FROM constants AS c
JOIN asset_entries AS a ON a.guid = c.value
WHERE c.object_id = 1708536024 AND c.type = 'EffectAsset'
ORDER BY c.name, a.name;
```

For example, `ProjectileEffect` resolves to `Vfx_Alchemist_PoisonBolt_Projectile_01`. The `english` table maps localization GUIDs to English text. The `sources` table records SHA-256 hashes for the gameplay catalog, English localization and bundle metadata. All three matched the installed Steam files during verification.

## Verified in the running client

| Configuration | Server damage | Health displayed after one Space cast |
|---|---:|---:|
| Shipped projectile constants | 12 | 88 / 100 |
| Same ability with the JSON override | 17 | 83 / 100 |

Both tests loaded `TrialsofMountAras` in the separate Battlerite copy with the local match server on loopback. The supplied `Lucie-modded-hit.png` is the second run's in-game capture.

In the two-slot test the client and server agreed on **100 → 83 → 97 → 100** after Space, Q, Q. The first potion restored 14 and the second restored the remaining 3. The first heal is captured in `Lucie-healing-potion.png`.
