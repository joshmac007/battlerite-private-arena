# Mixed Arena client verification

## Choosing a test

| Change | First check | When to open the game |
| --- | --- | --- |
| Damage, costs, hit rules, or timing | Run the relevant room regression and replay the affected saved retail encounters. Compare the first divergent tick, actor, and field. Record the retail gameplay version. | When the change also affects what the player sees or can input. |
| Controls, animation, effects, HUD, or replicated state | Run the room check if combat changed. | Use a short native encounter through cast, impact, and recovery. Check the owner and opponent views, and let replays flush. |
| Installer, lobby, rounds, scoring, or release candidate | Run the focused check for the changed behavior. | Exercise the affected match format end to end. Before shipping, run both 2v2 and 3v3 against the same extracted release ZIP and record its hash. |

For example, `combat/run_tests.ps1` (under `work/arena-native`) compiles and exercises Bakko's combat with both team sizes inside the room simulation. It requires no client launch. A matching result across private clients establishes replication. A comparison with a recorded retail cast establishes which measured parts of the ability match that version of Battlerite.

`build_observer.py` builds a separate observer installation under the verification directory on D:. It instruments the private client’s normal input sampler and reads the data returned by its native top-bar UI binding. The observer leaves the retail Steam install untouched.

`run_mixed.py 4` or `run_mixed.py 6` creates a fresh data directory and executable root for each player. Choose a staged `MixedArenaHost.exe` with `--host` and an observer build with `--observer`. Each process connects to the test host on loopback UDP port 54373. A full test takes roughly five minutes. Wait for its process cleanup before launching a second match on this port.

The four or six players travel from their real spawn positions using the observed native champion transforms and the installed Mount Araz collision geometry. The first round runs into sudden death. Subsequent rounds use normal ability and movement input. Use `verify_mixed.py <run-directory>` to check all owners, scores, gates, movement, health, rounds and available native component links.

* `--hud-probe` stops once all clients have supplied eleven seconds of visible UI binding data in the opening fight. The run directory includes `probe-complete.txt`.
* `--projectile-probe` adds a four-player opening exercise to the full match. Bakko aims the first Blood Axe at Illaoi and the second up an empty lane. `verify_projectiles.py <run-directory>` checks two separate input presses, native projectile ownership and directions, health readback and the visible countdown into sudden death.
* `build_observer.py --source <private-client> --observer <fresh-directory>` builds from a particular clean guest installation. The run records its source path and host address.
* `--address <lan-ip>` binds the host and connects the clients through that adapter. All simulated seats still run on one computer.
* `--roster Illaoi,Bakko,Thorn,Bakko,Thorn,Thorn` adds a six-player opening duel. Bakko wounds Thorn, then Thorn performs the three-hit chain and fires a two-shot volley during the first round. `verify_thorn.py <run-directory>` compares the visible native champion types, status and projectile owners, damage, healing, pulled position, deaths and subsequent resets in every client.
* `--defense-probe --roster Illaoi,Bakko,Thorn,Bakko` stages a four-player first-round duel before the timeout. Bakko raises Bulwark, Thorn attempts a frontal claw, then Bakko dashes through the same stationary opponent. `verify_defense.py <run-directory>` checks the attack and defense inputs, replicated guard/impact/stun/carry objects, health, settled movement and the full three-round match.

The Illaoi owner's screenshots are stored beside that process's CSVs. Seat assignment follows connection order and can differ from the client directory number. The full run captures the final scoreboard and post-match transition. Inspect the image before publishing it because several clients sharing one GPU can render after their simulation becomes ready.

## Stock owner hotbars

The owner probe combines `--defense-probe --owner-probe --roster Illaoi,Bakko,Thorn,Bakko` with four seats. It stops after the Bakko client reads both defensive cooldown deadlines from its native ability tables. The observer records the game’s predicted and authoritative deadline fields separately in `mixed-owner-slots.csv`. It records the currently casting ability type and index in `mixed-owner-casts.csv`.

The four-client run `4-mixed-dffed834` used host SHA-256 `4F5E6E3CCE4E1257838729B4475D21465AE7BC982B54467F6FD9AE3C9BF66EF0`. Both Bakko owners had 17 bindings, 50 ability rows and four groups. Thorn’s owner had 17 bindings, 56 ability rows and five groups. Remote ability lists were empty. The Bakko client reported Bulwark at index 5 and Shield Dash at index 6. The authoritative deadlines were 38.5 seconds for Bulwark and 43.9 seconds for Shield Dash and its EX. The original retail hotbar showed the portrait and spell icons. Its predicted deadline stayed at zero, and the captured Q icon showed no visible countdown. A player should rely on the host’s actual cast acceptance for these cooldowns.

Run `../bootstrap/verify_owner_kits.ps1` to compare the Thorn initializer against all 3,382 bits of its local v410 replay fixture and verify the seven primary bindings and cooldown set/clear updates on both supported stock kits. The Bakko layout comes from the installed game definitions and was checked in the four-client match.
