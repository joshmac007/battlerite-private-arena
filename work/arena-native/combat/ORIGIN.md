# Bakko combat slice

`StockBakkoRules.Load` reads the unmodified retail `Battlerite/Gameplay.go.bin` with the shipping `StunShared.SJSONBinary.Decode` method. It follows Bakko's first two equipped slots, the referenced cast objects, and inherited constants. The build tested was Steam 25058153, gameplay SHA-256 `64d3150bb4f00cfcc8315d50c4870af68866ce96e9c36aaf3d8fa0ca8c0d4787`.

| Original object | Fields used |
|---|---|
| Vanguard, 1422481252 | Ability1, Ability2, MaxRage (3) |
| WarAxeAbility, 713928362 | 0.35 s cast, 0.20 s postcast |
| WarAxe, 1640974659 | 9 damage, 90° angle, 1.9 radius, 1 charge, 6 energy, 0.6 s Blood Axe cooldown reduction |
| BloodAxeAbility, 375275413 | 0.50 s cast, 0.20 s inherited postcast, 3.5 s cooldown |
| BloodAxe, 143096614 | 16 base damage, 4 per charge, speed 28, range 9.5, radius state 0.4, 6 energy |

The shipping English War Axe description confirms its hit builds weapon charges and reduces Blood Axe cooldown. Blood Axe's text explicitly describes bonus damage per weapon charge. Its original projectile declares a synchronized integer called `RageOnCast`.

The room implements combat timing, hit tests, resource accounting, team filtering and damage on a private host. Its implementation choices include a body against a 90° full cone, one resource award per successful cleave, charging Blood Axe on release, colliding with the closest hostile on the current tick, and allowing simultaneous trades. These details should be tested against real matches if exact parity matters. Combat currently covers Bakko's first two unmodified abilities. The room takes health, target radius and map collision from the caller.

The tested retail assembly's `DebugGameController.StartTraining` calls `DebugHost`, which calls `#vNb.#c1b.Create(GameDataInner, StackableDefinition, int, GameHostData, IAutomatedTesting)`. Inspection of the shipped method bodies showed `nop; ret` for that factory's Create, Update and Shutdown. Calling that route cannot start a match simulation. This observation applies to the specific shipping entry point inspected.

## Where War Axe's shipping client starts

War Axe inherits the Melee template (71616007). The template declares `TargetsHit` as a list synchronized to all clients. The retail `StunShared.MurMurHash3.Hash("TargetsHit")` returns 1783889892. Across the 38 installed managed DLLs this hash was found as an integer instruction in four method bodies, all client-side Spawn callbacks. The callback registered for Melee, `#f.#Bt.Spawn(Gameplay.GameClient,...)`, calls GetList with that hash, enumerates the existing targets, gets their positions, runs the stock HitEffect, and dispatches a client event. No WarAxeAbility-specific or WarAxe-specific game-object script registration was found. Blood Axe's `#f.#Zt` is registered. Its Update selects a visual effect using RageOnCast and MaxRage. Destroy selects the appropriate impact effect. The stock data also carries a named getter for a laning-mode damage variation. An ability-value getter and a synchronized hit list still require someone to calculate and publish the hit.

All twelve archived MergedUnity assemblies retain a Melee presentation callback and a no-op server factory. In the oldest examined manifest (5485315012181694772), StartTraining reaches UI_ServerListManager.DebugHost, UnityCore.Core.HostGame and ultimately UnityMain.UnityGameServerHelper.Create. The named helper's Create, Update and Shutdown are all no-ops. No matching War Axe callback was found in the archived MergedShared and Assembly-CSharp assemblies. Upstream SKYNET commit `3fc810ba069637d5811d7c4250641a64445a4f1d` has its transition to BuildGameHandler commented out. Local VesperMatch, OfflineTrainingMatch and TrainingDummy sources are additions. A runnable authoritative server tick and its hit-resolution handlers remain missing from these sources. The filename of the original server implementation is unknown.

For reproduction, compile `TraceMelee.cs` with the local Mono.Cecil reference, then pass the installed Managed DLL paths or the archived MergedUnity paths on its command line. `retail-registered-scripts.txt` and `older-registered-scripts.txt` contain the scan output.

Run `run_tests.ps1` from this directory. Supply a retail game directory as its first argument to override the default D: Steam path. The regression loads the stock data once and exercises 2v2 and 3v3 without starting Battlerite.
