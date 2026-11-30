# Running gates concurrently

Status 2026-11-29: fixed. Concurrent replay-driven gates now give the same totals as serial runs (verified below).

## Symptom

Several gates started at once gave broken results: character positions were missing, check counts dropped, and
some pass rates collapsed. Examples: ShenRao kit table 1070/1388 (77.09%) against 3689/3793 (97.26%) serial, and
ShockBlast hits 55/181. Run one at a time, the same settings gave normal results. Nothing was printed and the exit code was 0.

## Root cause

`Net/Components.cs` `ComponentRegistry.Load` calls the retail loader `Gameplay.DataIO.DataIO.Load(dataDir, ...)`
to resolve per-type component chains. The retail loader opens `Gameplay.go.bin` and `Enums\*.enum.sjson` with
`File.Open(path, FileMode.Open)`. That means FileAccess.ReadWrite with **FileShare.None**, and it keeps the
handle for the whole load (about 3–8 s). This was confirmed with a lock probe: while DataIO.Load ran, a
`FileShare.ReadWrite|Delete` reader failed on Gameplay.go.bin 436 times and on 4 Enums files.

Two gates using the same data folder (`dataserver/data/v409` for the v409 kit gates, `D:\...\Battlerite\Battlerite`
for v410 replay tools) therefore collide:

1. Process B's own `DataIO.Load` throws an IOException while process A holds the file.
2. The `ComponentRegistry` constructor **caught every exception** and only stored it in `Error`.
3. After that, `ComponentCodec.Decode` turned every entity's component section into a `RawComponentPayload`
   ("registry unavailable"). So `NetworkMovement` and `Movement` were never decoded: no positions, no line-of-sight,
   no movement state. Kit gates silently skipped everything that needs a position, which is why the check counts dropped.

A secondary effect: `NetworkSchema.LoadNames` / `RetailCatalog.Load` (shared reads, retry 5 s) could throw
"file in use" during another process's DataIO.Load. Croak, Destiny, Taya and Varesh had already worked around this
with a per-PID temp copy of the schema folder, and ShenRao with a retry loop. Those workarounds did not cover the
component registry.

The retail code's Console.Out/Console.Error replacement writes no log file during gate runs (checked: no new files
in bin, cwd, %TEMP% or LocalLow). Each process has its own console, so it is not a shared-state problem. Note that
`Console.Error.WriteLine` after retail data loads is swallowed. Write to `Console.OpenStandardError()` instead.

## Fix

- `Net/SharedFile.cs`
  - New `RetailDataCopy`. `Create(dir)` copies the data folder into `%TEMP%\datahost-data\<pid>-<guid>` using shared
    reads with retry. It skips ClientReplays, AccountVanity, Localization, VoiceOver, Content-Data, Settings and cache,
    which DataIO.Load does not need (`data/v409` omits them). `Delete` removes the copy. Copies left by dead processes
    are removed by the next `Create`, and a half-made copy is deleted if copying fails.
  - `SharedFile.Open` retry window raised from 5 s to 60 s (`RetryAttempts=240`). New `SharedFile.Copy` uses the same retry.
- `Net/Components.cs` `ComponentRegistry`
  - DataIO.Load now runs on the private copy, so the exclusive handle never touches a shared file. The copy is deleted
    after the chains are built.
  - Throws if no chain resolves.
  - New `Require()` throws `InvalidOperationException` when the registry failed to load. `DATAHOST_ALLOW_RAW_COMPONENTS=1` opts out.
- `Net/ReplayReader.cs` `ReplayWorld` constructor calls `ComponentRegistry.For(schema).Require()`, so **every replay-driven
  gate fails loudly** instead of silently dropping component data. This was checked by holding an Enums file of a
  `--data` copy exclusively: ShenRaoGate stopped with "ComponentRegistry failed to load the retail data layer (...): IOException ...".
- `Data/RetailCatalog.cs` read retry raised to 60 s, the same as SharedFile.
- `build_data_host.ps1`: added the missing `Net/SharedFile` to the compiled-in Net sources. NetworkSchema already
  depended on it, so that build was broken.

Rebuilt `bin/DataHost.Net.dll` and `bin/DataHost.Data.dll`. Kit gates, KitApi and the Sim reference these DLLs, so
they pick up the fix without a rebuild. Exes that compile the Net sources in (`build_host.ps1`,
`build_data_host.ps1`, `RoundTripTest`/`RoundTripV409`, which were rebuilt) need their own rebuild.

## Verification (gate totals, kit table pass/checks)

| gate | serial | 8 concurrent, before fix | 8 concurrent, after fix |
|---|---|---|---|
| ShenRao | 3689/3793 | 3689/3793 | 3689/3793 |
| Jade | 38477/39985 | **23280/32291** | 38477/39985 |
| Croak | 4994/5153 | **2802/3980** | 4994/5153 |
| Ezmo | 9219/9493 | 9219/9493 | 9219/9493 |
| Iva | 4749/5011 | 4749/5011 | 4749/5011 |
| Freya | 1093/1102 | 1093/1102 | 1093/1102 |
| Varesh | 1095/1109 | 1095/1109 | 1095/1109 |
| Taya | 2560/2724 | 2560/2724 | 2616/2713 (gate rebuilt by its author at 19:06; serial rerun then gave 2616/2713) |

Further runs after the fix:

- 12 concurrent kit gates (ShenRao, Croak, Ezmo, Iva, Freya, Varesh, Taya, Destiny, Pearl, Sirius, Lucie, Thorn): identical
  to the serial run. Taya and Destiny differed only because they were rebuilt between the two runs. A back-to-back rerun matched.
- ProjectileGate, StrikesGate and MovementGate run concurrently with each other and with 4 kit gates: report JSON byte-identical
  to serial. These read pre-extracted track files and never build a ComponentRegistry, so they were never affected.

Which processes failed in a broken run depended on timing. Only gates whose DataIO.Load overlapped another
process's load were hit, which is why ShenRao was fine in one concurrent run and broken in another.

## Possibly affected earlier numbers

These could have been affected: any result from a tool that builds a `ReplayWorld` / `ComponentRegistry` while another
process ran DataIO.Load on the same data folder. That includes the v409 kit gates (`bin/*Gate.exe` under Kits), the v410
replay tools (EffectsGate, ApplicationsGate, RitesGate, VitalsGate, MatchGate, SnapshotGate, DrillRunner, SpawnParity,
Host ShadowReplay/HostAllReplay/PrivateRoundTrip, RoundTripTest/RoundTripV409, KitCensus/KitProbe), and an Oracle probe
running alongside.

The telltale sign is a check count lower than the serial count for the same code. Signs seen in outputs/ on 2026-11-29:

- `Data host - ShenRao kit gate.json` showed 1070/1388. It was regenerated after the fix: 3689/3793.
- `Data host - Pearl kit gate.json` variant sweep: the per-variant check counts vary (3822–4435 against 4347 base).
  Some of that may be real variant effects, but sweep rows run during contention should be rerun.
- Any variant sweep or A/B comparison whose rows ran concurrently, because single rows may have run with raw components.

Not affected: Projectile, Strikes, Movement, Cast and Exact gates driven by track files, because they have no component
registry. The exception is the tools that *produce* track files (`specs/tools/*`, `Cast/tools/research/Ext.cs`), which
decode replays.

## Remaining shared paths (not part of gate runs)

- `%TEMP%\movement-tracks\actors` is read by MovementGate and ExactMovementGate and written by
  `specs/tools/movement/run_movement_tracks.ps1`. Re-extracting while a gate reads it gives that gate a partial set. Run extraction alone.
- `specs/tools/effects/run_all.ps1` uses `%TEMP%\effects` (`gameplay.json`), and `fx.py` uses a fixed scratch path:
  one extraction at a time.
- `Oracle/common/RetailWorld.cs` still calls DataIO.Load on the shared retail folder. While an Oracle probe loads (a few
  seconds), other processes' shared reads of Gameplay.go.bin retry. They now retry for 60 s, so this only delays them.
- Gate report outputs (`outputs/Data host - <X> gate.json`) are fixed per gate: two runs of the *same* gate with default
  output paths overwrite each other. Pass an explicit out path for parallel variants.

## Rules for new code

- Never point retail `DataIO.Load` at a shared folder. Use `RetailDataCopy.Create` / `Delete`, as ComponentRegistry does.
- Read game files with `SharedFile.Open` / `SharedFile.Copy` (FileShare.ReadWrite|Delete, 60 s retry).
- Do not swallow data-layer load failures. Throw, or call `ComponentRegistry.Require()`.
- Temp files: put the PID or a GUID in the path.
