# Friend play on the sim host (1v1 / 2v2 / 3v3, all 28 champions)

**November 30, 2026 · branch `data-driven-host` · Steam build 25058153**

The Sim Arena kit runs the data-driven host (`DATAHOST_MODE=sim`) for a match against a friend over LAN or a VPN. It is a separate install, so Team Arena (`D:\Battlerite Private Team Arena`) and the manual launcher (`outputs/Play private 2v2.cmd`, pinned old host) stay as they are.

## Install

1. Build the kit, or use the one already built: `D:\Vesper Private Training\verification\arena-native\Sim Arena - friend candidate.zip`.
   ```
   powershell -File dataserver/build_data_host.ps1 -SimOutput <new dir>
   python package_sim_arena.py "<verification>/Team Arena candidate.zip" <new dir> "<out>.zip" friend/Start here.txt
   ```
2. Each player extracts the ZIP to its own folder outside Steam and runs **Install Sim Arena.cmd**. This copies the Steam game (build 25058153) into `private/client`, about 2.5 GB. It also installs the sim host into `private/server-sim`. Installed and checked on this PC at `D:\Battlerite Private Sim Arena`.

## Host and join

* **Host:** open **Host 1v1.cmd**, or Host 2v2 / Host 3v3.
  1. Choose the IPv4 address your friend can reach (LAN, or the VPN adapter: Tailscale, ZeroTier, Radmin).
  2. For every seat, pick a champion (name or number) and up to five battlerites. Enter takes the champion's retail default loadout (marked `*`); 0 takes none. Seat 1 is you. Later seats go to players in the order they join: odd seats are team 1, even seats team 2.
  3. Your client starts and takes seat 1. Then the launcher prints `BRA@ip:54373`. Send that to your friend.
* **Join:** open **Join Sim Arena.cmd** and paste the invite.
* **Network:** the host's UDP port 54373 must be reachable. Allow `MixedArenaHost.exe` through Windows Firewall. On a VPN no router setup is needed.
* **Without prompts:** `Host 1v1.cmd -Roster "Jade+Gunslinger+DeadlyFocus,Croak"`. Battlerite names can be the retail type (`PowerShotUpgrade`), that name without `Upgrade`, or the English name with the spaces removed. The full list is in `champion-roster.json`. A wrong name stops the host with the list of valid names.
* **Logs:** host log, `shadow.ndjson` and client log for each session are in `private/sessions/sim-*`.

## What changed for this

* **1v1:** the host, ArenaMatch, the HUD projection, the control frame and the player movement table now accept 2 seats as well as 4 and 6. Retail 1v1 spawn points are (-19.25, -1.5) and (19.25, -1.5); that comes from the v410 private 1v1s `261130-051444` and `-052127`, and the existing spawn formula already gives those points. The generated opening is generic (TeamSize = seats/2). `rules/tests/run_rules.py` now covers 1v1, 2v2 and 3v3 series plus the vortex.
* **Battlerites for every seat (sim mode):** `HostRoster.ResolveRites` resolves each name against the champion's retail `AllBattlerites` list. The result goes to MatchSim and to the BattleriteStateSystem child, so clients see the loadout. The legacy room gets no battlerites, so any champion's battlerites work.
* **Internet readiness (feel.md item 7):**
  * The init envelope is sent ReliableOrdered, behind the reliable kit preloads.
  * Every later world envelope is sent UnreliableSequenced, and only after the client has acked the init tick. Envelopes before that ack are dropped, so an unreliable spawn can never overtake a reliable preload.
  * Both Worlds (host World and MatchSim World) compose each recipient's snapshot against the snapshot that recipient acked. The ack is the newest world tick the client puts in every input message (`World.AckTick`). Entities whose acked state is behind are added back to the include list (`World.NeedsResend`). Removals repeat until acked.
  * `DATAHOST_SNAPSHOTS=reliable` restores the old ReliableOrdered path.
  * The host also takes the retail install from its second argument, so a friend whose Steam is not under `D:\Steam` can host.
* **Test tools:**
  * `mixed-test/UdpImpair.cs` is a UDP relay that adds latency and loss. The game's Lidgren is a release build without `SimulatedLoss`.
  * `run_mixed.py 2 … --client-port`.
  * `mixed-test/verify_friend_match.py <run>` checks the result, health and death agreement across clients, sim deaths and client logs.
  * `mixed-test/feel_friend_compare.py` builds the FeelProbe table.

## Verified (two real clients on this PC, scripted `--kit-cycle` observers, `datahost-drill-observer12`)

| Run | Host | Setup | Result |
| --- | --- | --- | --- |
| `2-mixed-8fab2707` | `datahost-friend01` (reliable snapshots) | 1v1 Jade vs Croak, loopback | 0-3 by elimination, phase Finished; 7,764/7,764 health samples agree; 3 deaths agree with 3 sim Death events; 187 hits |
| `2-mixed-ae56c0c5` | `datahost-friend02` (acked, unreliable) | 1v1 Ashka (Heat, Fire Ward, Blaze) vs Pearl (5 defaults), loopback | 3-0, Finished; all 6,364 samples agree (3 transient values between the other client's samples); deaths 3 = 3; acks 16,439 applied |
| `2-mixed-0ecefb92` | `datahost-friend03` (acked, unreliable) | 1v1 Jumong (Power Shot, Rejuvenating Shot, Viper) vs Shifu, **through UdpImpair: 60 ms each way (RTT 122 ms) + 2% loss each way** (947 of 46,771 datagrams to the host and 960 of 48,174 to the clients dropped) | 0-3, Finished; all 7,934 samples agree; deaths 3 = 3; 446 envelope gaps from loss with no stall |
| `4-mixed-bef5c553` | `datahost-friend03` | 2v2 regression (Taya, Varesh + Mute + Ruin, Ezmo, Iva), loopback | 0-3, Finished; 3 other clients x ~11,660 samples all agree with client 1; 6 deaths agree with 6 sim Death events; codec 231,758/231,758 entries |

**Launcher smoke test (installed kit, stock private clients, no bots):** `Host 1v1.cmd`-equivalent (`SimArena.ps1 -Mode Host -TeamSize 1 -Address 127.0.0.1 -Roster "Croak+TwinStrikes+Momentum,Jade"`) started the sim host from `D:\Battlerite Private Sim Arena\private\server-sim`, printed `BRA@127.0.0.1:54373`; `SimArena.ps1 -Mode Join` with that invite took seat 2; the match reached Fighting with both clients acking within 1 tick over UnreliableSequenced (session `sim-b79a5361...`). A misspelt battlerite stops the host with the list of valid names (seen in `host.err`).

**Codec:** `PrivateRoundTrip.exe` decodes and re-encodes every client recording bit-identically.

| Run | Entries identical |
| --- | --- |
| `8fab2707` | 68,983/68,983 |
| `ae56c0c5` | 68,631/68,631 |
| `0ecefb92` | 92,467/92,467 |

**Client errors:** none new except the cosmetic sprite warning below. Every other client log line also appears in the earlier 4-seat drill runs: `_Commands` buffer resize, the MatchLoadingGlue loading-screen exception, `IsOfType failed` for id 0. The 2v2 adds `StringListSystem.Nodes` resize (every drill run) and "Trying to get state Position on { Id: 0 }" (Taya seat; also in the Taya drill run `4-mixed-78434838`).

**FeelProbe** (p50 / p95; recordings of both clients):

| Metric | reliable, loopback | acked, loopback | acked, 60 ms + 2% |
| --- | --- | --- | --- |
| Arrival spacing (ms, steady frames) | 33.3 / 38.8 | 33.3 / 38.9 | 33.1 / 39.7 |
| One-way arrival jitter (ms) | 6.7 / 140.6 | 6.6 / 28.5 | 6.5 / 41.4 |
| Reprediction error, steady moving (m) | 0.0001 / 0.0004 | 0 / 0.0001 | 0.0003 / 0.0006 |
| Reprediction error, start ticks (m) | 0.073 / 0.098 | 0.079 / 0.103 | 0.074 / 0.102 |
| Reprediction error, stop ticks (m) | 0.0001 / 0.110 | 0.0001 / 0.117 | 0.0001 / 0.0002 |
| Press to server cast start visible (ms) | 57 / 190 | 59 / 219 | 160 / 223 |
| Envelopes with tick gap > 1 | 0 | 2 | 446 |

Under 2% loss the client still gets an envelope about every 33 ms, and corrections stay at loopback levels. The extra press-to-cast time is the added 122 ms RTT.

## Known limits

* **Bots, not people:** tests use scripted observers that cycle abilities. Two humans have not played a match on the sim host yet.
* **Battlerites in live play:**
  * Offline drills cover them: 1,500 scenarios, 1,472 pass.
  * Live play covers only the three loadouts above plus Ashka Heat from the drills.
  * Rites that grant or replace an ability may not have a row in the client's ability table. The server still casts them; the client may not predict them.
  * Many rites have no replay evidence (HANDOFF open problem 5).
* **Missing battlerite icon (cosmetic, open):** with Jumong's loadout, the client logged 1,566 warnings about the `Oldur_TimeBender_64` sprite (missing AddAssetRef). Gameplay was unaffected.
* **Elevator before the first snapshot:** a client that is still loading the map does not ack the init tick, so it gets no envelopes until it does. The cost was 0.4 to 2.8 s, inside the 10 s elevator.
* **Gameplay fidelity is HANDOFF's:** whole matches diverge from retail after a few seconds (missed heals and similar). Varesh Hand of Punishment EX behind a wall is still open.
* **Seat order is join order:** seat 1 is the host, whose client joins first. In 2v2 and 3v3, tell friends the order to join.
* **The relay test is not the internet:** the impaired test ran on one PC, with constant latency and random independent loss. Real links add jitter and burst loss. Burst loss is handled by acks and resends, but it was not measured.
* **Lidgren connection:** the connection timeout is still the default. A long outage disconnects the player, and the host then ends the match.
