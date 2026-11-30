# Data-driven host (Milestone 1)

Goal: rebuild the private server the way the retail game was built. Generic objects whose
network fields come from retail data, behaviour from shared components, and per-object
scripts only for the bespoke residue. Evidence: `outputs/Battlerite - template coverage map.md`.

Milestone 1 (2026-11-29) is proven without launching the game:

1. **Retail data model** (`Data/`): every `Gameplay.go.bin` type with resolved inheritance, typed
   constant lookup and inherited state declarations.
2. **Generic network codec** (`Net/`): decode and encode any entity entry with the retail
   `GameValueSerializer`. Gate: bit-identical re-encoding of every entity entry in the v410 replays.
3. **Projectile component plus replay gate** (`Components/`, `Harness/`): data-driven projectile
   simulation compared against original v410 projectile releases.

## Status (2026-11-29)

Verified (rebuilt and rerun by the orchestrator):
- `build_net.ps1` → `bin/RoundTripTest.exe`: 460,883/460,883 v410 replay entity entries re-encode
  bit-identical, 263 object types (`outputs/Data host - wire round trip.json`), including the per-type
  component section (NetworkMovement hero positions, Arena events; `Net/COMPONENTS.md`).
- Net fixes (2026-11-29, `Net/COMPONENTS.md` "Private clients"): `NetworkSchema` mirrors the private client's type
  order (custom ids last) for private `NetworkStructure.bin` files, `EntityCodec.Encode` has no 512-bit cap, and the
  component registry loads the schema's own `Gameplay.go.bin` (Illaoi decodes). RoundTripTest adds a no-padFill
  check (460,883/460,883). `bin/PrivateRoundTrip.exe` (all saved runs, no workarounds): 15,460,961/15,462,875 entries;
  every difference is a relayed retail packet with stale pad bits (1,910) or one host-written out-of-range MirrorImage
  Position (4).
- v409 replays (2026-11-29): `bin/RoundTripV409.exe` (built by `build_net.ps1`; `RoundTripTest.exe --data <dir> --version 409`
  does the round trip alone) decodes with the v409 data in `data/v409` (copied from `Battlerite\Old\409`): 43/43 installed v409
  replays, 5,655,738/5,655,738 entries bit-identical, plus 49 more v409 recordings in `Old\409\ClientReplays` (1,043,804/1,043,804).
  v409→v410 changes only 100 `SharedSeason*` types (wire indices shift) and one season end date; gameplay code is the same, so v409
  replays count as behaviour evidence. All 28 champions appear (all 18 missing from v410). Report: `Data host - v409 round trip.json`.
- `build_data.ps1 -Run` → `bin/DataSelfTest.exe`: 88/88 checks; constant lookup matches the old host
  reader on 44,215 (type, name) values with 0 mismatches.

Component gates (each rebuilt and rerun by the orchestrator; replay-seeded against v410 originals):

| Library | Build | Headline result | Report |
| --- | --- | --- | --- |
| Runtime (World, snapshots) | `build_runtime.ps1` (`-Test`: `RuntimeTests.exe`) | 95.4% entries bit-identical vs retail with inferred acks; send rules characterized; host features (component flag, re-spawn, element touch, discard, pass-through removal, per-recipient projection, encoding helpers) unit-checked | `snapshot gate.json` |
| Projectile | `build_components.ps1 -Run` | 2,664/2,750 flights (96.9%); hits 938/977, range ends 1,055/1,088, walls 107/111 | `projectile gate.json` |
| Cast | `build_cast.ps1 -Run` | release tick exact 88.2% of 4,679; energy 99.5%; chain link 98.8% | `cast gate.json` |
| Strikes (Melee/Throw/Area/PBAoE) | `build_strikes.ps1 -Run` | melee hit lists 787/789, throw landing 658/658, targets 631/632 | `strikes gate.json` |
| Movement (Dash/Travel/Knockback, walking) | `build_movement.ps1 -Run` | positions ≤0.1 m 703/880 objects; walking ≤2 cm 76% of ticks | `movement gate.json` |
| Effects (mods, buffs, damage) | `build_effects.ps1 -Run` | speed 153,435/163,140 ticks; damage 2,657/2,694; energy 1,048/1,053; buff applications (recipient+Duration from data) 2,586/2,954 | `effects gate.json` |
| Rites | `build_rites.ps1 -Run` | 59/59 rite-caused constant changes predicted, 0 false positives | `rites gate.json` |
| Kits: Ashka (`Kits/`) | `build_kits.ps1 -Run` | 2,620/2,815 kit checks (93.1%); Ignite 98.9%, Fire Storm channels 98.8-100%, Fire Ward 100%, Molten Fist 72.8%, FireWallLine 4% (rule open) | `Ashka kit gate.json` |
| Retail authority (`RetailServer/`: retail #mY/#JY cast + #E7b walk, IsServer patched copy) | `build_retailserver.ps1 -Gate` | release exact 87.0% vs library 88.21% (89.9% vs 88.0% excluding the 139 charged-variant casts the retail tables lack); energy 99.48% both; walking position pass 76.8% vs Locomotion 77.6% (identical within 1 mm on 98.3% of ticks); 127 us per champion cast tick, 8.6 us per walk command | `retail cast gate.json` |

Reports are `outputs/Data host - <report>`. Kit scripts: `Kits/KitApi.cs` (hooks + KitEffect records, applied by the host) and `Kits/<Champion>/`. Each folder's final notes and open items are in its spec.

### Champion kits (all 28; verified 2026-11-29 19:30 in one sweep, 4 gates at a time after the concurrency fix)

Each kit has a replay gate `bin/<Champion>Gate.exe` and report `outputs/Data host - <Champion> kit gate.json` (kit
table, measured switches with the rate of each alternative, what remains, change requests). v410 evidence for 10
champions; the other 18 use the v409 replays (gameplay identical; `data/v409/`).

| Champion (retail folder) | Kit-table checks | Evidence |
| --- | --- | --- |
| Freya (Ravener) | 1,093/1,102 (99.2%) | v410 |
| Varesh (Inhibitor) | 1,095/1,109 (98.7%) | v409 extra recordings only |
| Shifu (Spearmaster) | 3,295/3,375 (97.6%) | v409 |
| Pearl (Inquisitor) | 4,234/4,347 (97.4%) | v409 |
| Lucie (Alchemist) | 1,292/1,327 (97.4%) | v410 |
| Poloma (Psychopomp) | 3,494/3,590 (97.3%) | v410 |
| Jumong (Seeker) | 4,953/5,090 (97.3%) | v409 |
| Shen Rao (DragonLord) | 3,689/3,793 (97.3%) | v409 |
| Thorn (Thorn) | 2,706/2,783 (97.2%) | v410 |
| Ezmo (Stormcaller) | 9,219/9,493 (97.1%) | v409 |
| Croak (Ranid) | 4,994/5,153 (96.9%) | v409 |
| Zander (MirrorMage) | 5,720/5,905 (96.9%) | v410 |
| Blossom (Druid) | 14,847/15,329 (96.9%) | v409 |
| Sirius (Astronomer) | 4,030/4,163 (96.8%) | v410 |
| Taya (Nomad) | 2,620/2,713 (96.6%) | v409 |
| Pestilus (BloodPriest) | 14,217/14,705 (96.7%) | v409 |
| Jade (Gunner) | 38,477/39,985 (96.2%) | v409 (40 recordings) |
| Destiny (MetalWarden) | 484/503 (96.2%) | v409, one match only |
| Rook (Glutton) | 4,475/4,662 (96.0%) | v409 |
| Bakko (Vanguard) | 7,354/7,671 (95.9%) | v409 |
| Ulric (Paladin) | 1,091/1,142 (95.5%) | v410 |
| Raigon (Swordmaster) | 1,185/1,243 (95.3%) | v410 |
| Iva (Engineer) | 4,749/5,011 (94.8%) | v409 |
| Ruh Kaan (Harbinger) | 2,160/2,282 (94.7%) | v409 |
| Ashka (Igniter) | 2,620/2,815 (93.1%) | v410 |
| Jamila (Stalker) | 4,785/5,192 (92.2%) | v409 |
| Alysia (FrostMage) | 6,076/6,624 (91.7%; 97.8% without per-tick Chill-meter rows) | v410 |
| Oldur (Herald) | 7,058/7,737 (91.2%) | v409 |

All 28: 162,012/168,844 checks (96.0%). Rites never equipped in any recording are scripted from retail constants
but unverified; each report lists them.

Other gates: isolated drills `build_drills.ps1 -Run` (1,500 scenarios: 1,471 pass / 3 fail / 26 unknown after the 2026-11-29 corrections, each listed with its source (replay, data-only or rig) in `outputs/Data host - drills.md`; the 3 left need two patches outside Kits/Drills: Effects/Damage.cs HitModifiers must not count DirectionalShield DamageFactor as outgoing damage (Blossom Puff, Ezmo ArcaneBarrage), MatchSim must keep constant-less generic objects owned by a kit script alive (Thorn EvilClutch -> Whiplash)), exactness
pass `build_exact.ps1 -Run` (noise vs real failures), retail-code oracle `build_oracle.ps1`, retail server branches
headless `build_retailserver.ps1 -Run` (`specs/oracle-findings.md`), feel audit `Feel/build_feel.ps1`
(`specs/feel.md`), spawn parity `build_parity.ps1`, concurrency notes `specs/concurrency.md`.

Kit build layout (2026-11-29): `Kits/KitApi.cs` is compiled alone into `bin/DataHost.KitApi.dll` (`build_kitapi.ps1`). Kit DLLs
(`build_kits.ps1` → `DataHost.Kits.dll` = Ashka, `build_kit_<champion>.ps1` → `DataHost.Kits.<Champion>.dll`) and the Sim reference it
and never compile KitApi.cs themselves, so every kit registers into the one `KitRegistry` MatchSim reads. KitApi changes stay additive.
Host obligations for the optional KitApi surface: `Kits/HOST-CONTRACT.md`. Kit/Sim builds dot-source `build_common.ps1`: compile to a
temp folder, move into `bin/`; a locked target is renamed to `<file>.old-<stamp>` and removed by the next build.

Specs with replay evidence: `specs/projectile.md`, `specs/cast-pipeline.md`, `specs/melee-throw-area.md`,
`specs/movement.md`, `specs/effects-and-buffs.md`, `specs/battlerites.md`, `specs/host-integration.md`,
`specs/retail-client-reuse.md` (retail collision, curve sampling and data layer are callable outside Unity;
1,401 client-registered object scripts listed in `specs/retail-registered-scripts.tsv`).

Facts every stream should use:
- Object age and buff expiry run on the world snapshot clock (envelope ms, about 34 ms per tick), not
  tick × 1/30 s. Cast windup/post-cast are counted in ticks (see `specs/cast-pipeline.md`).
- Prefer retail functions (`GeometryMath`, `CircleCollisions`, `SpatialMapCollision`, curve `Sample`) over
  re-implementations.
- Retail code replaces `Console.Out` once data loads; write through your own stdout handle.

## Shared conventions (all streams)

- Language: C#, compiled with the Roslyn compiler
  `work/training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe`
  (C# 7.3+ OK), targeting .NET Framework 4.x, referencing `MergedShared.dll` and `MergedUnity.dll` from
  `D:\Steam\steamapps\common\Battlerite\Battlerite_Data\Managed`. At runtime install an
  `AppDomain.AssemblyResolve` handler that loads from that folder (see `templates/DumpGameplay.cs`).
- Obfuscated retail members (`#abc`) are reached by reflection. Cache `MethodInfo`/delegates; never
  look them up per field in hot loops.
- Namespace `DataHost`. One folder per stream; each stream owns a `build_<stream>.ps1` in this folder
  that compiles its library sources plus its own test exe into `dataserver/bin/`.
- Game root: `D:\Steam\steamapps\common\Battlerite`. Data folder: `<root>\Battlerite` (contains
  `Gameplay.go.bin`, `NetworkStructure.bin`, `ClientReplays\*.clientreplay`). Gameplay version 410,
  Steam build 25058153.
- Python, if needed: `work/team-arena/editor/.venv/Scripts/python.exe -I` (no system Python).
- Reports go to `outputs/Data host - <name>.json` (machine-readable, includes counts and failures).
- Do not modify existing host files (`MixedArenaHost.cs`, `TeamArena*.cs`, `combat/`, `native-retail/`).
  Read them freely; copy logic you need into `dataserver/`.

## Existing references worth reading

- `combat/NativeArenaSchemas.cs`: parses `NetworkStructure.bin` rows with the client's own
  `Gameplay.DataIO.DataIO` parser; field descriptor layout (hash, SyncType, default/min/max GameValue,
  element type, precision) and group ends.
- `bootstrap/ArenaDeathStudy.cs`: replay record and world-envelope parsing, entity entry layout, field
  decoding with retail `GameValueSerializer.Deserialize`, removal payloads.
- `ArenaFrames.cs` `ArenaWireTypes`: wire type index = row order in `NetworkStructure.bin`.
- `combat/replay_world.py`, `combat/ReadRemoval.cs`: replay framing and typed removals.
- `templates/coverage_map.py`, `templates/DumpGameplay.cs`: retail data decoding and inheritance.
