# Vesper multiplayer verification

Battlerite Steam public build 25058153, depot 504371, manifest 4541455813401898316. The installed private client is in D:/Vesper Bellkeeper. The original Steam files checked against the kit's reference hashes.

## How the matches ran

Two Battlerite.exe processes on one Windows PC connected to the private host at 192.168.1.188 on UDP 54322. The host read a matching local Training recording up to simulation tick 300 to open the retail map. It then accepted live client input, assigned separate champion entities and computed movement, hits, guards, healing and victory. The tests supplied reproducible input sequences to the clients. A physical second PC and internet routing were outside this run.

## Native Training and combat

### Independent movement

Client 1 controlled actor 202/1.
Client 2 controlled actor 200/1.
Tick 404: 200/1 at (0.0, 0.0), 202/1 at (2.0, 0.0)
Tick 487: 200/1 at (-4.00000143, -3.49691078e-07), 202/1 at (2.0, 0.0)
Tick 577: 200/1 at (-4.00000143, -3.49691078e-07), 202/1 at (2.0, 3.86666822)
Tick 607: 200/1 at (-4.00000143, -3.49691078e-07), 202/1 at (2.0, 3.86666822)

Local evidence folder `D:\Vesper Private Training\verification\health-check-d833747f4d494c0db507f59c428678fa`.

### Banking Chime

Client 1 observed the redirected Chime and dummy health 60 to 52.
Client 2 observed the redirected Chime and dummy health 60 to 52.

Local evidence folder `D:\Vesper Private Training\verification\health-check-b22309c33ca64ff2a137a1fcc24f645d`.

### Death Knell

Client 1 observed interrupted Knell retaining 3 marks, then a confirmed 12-tick cast and 36 damage.
Client 2 observed interrupted Knell retaining 3 marks, then a confirmed 12-tick cast and 36 damage.

Local evidence folder `D:\Vesper Private Training\verification\health-check-5ca177d4d3e546a6acf363c85faf6bae`.

### Duel

Client 1 observed the duel winner at 182 HP and opponent at 0 HP.
Client 2 observed the duel winner at 182 HP and opponent at 0 HP.

Local evidence folder `D:\Vesper Private Training\verification\health-check-8112cf72418e445aa3ee3c6b8cc0ac07`.

### Discord and Tollgate

Client 1 observed Tollgate, Discord, DiscordDisc, DiscordPulse, GateSpent and HP 60 -> 52 -> 44 -> 36 -> 28 -> 16 -> 10
Client 2 observed Tollgate, Discord, DiscordDisc, DiscordPulse, GateSpent and HP 60 -> 52 -> 44 -> 36 -> 28 -> 16 -> 10

Local evidence folder `D:\Vesper Private Training\verification\health-check-7a353685505f4649a4da25faa1836a4d`.

### Hush, Canticle and Sanctuary

Client 1 observed Hush absorb 16, a charged Canticle return heal 10, a dodged telegraph, and Sanctuary absorb 20 from the linked ally.
Client 2 observed Hush absorb 16, a charged Canticle return heal 10, a dodged telegraph, and Sanctuary absorb 20 from the linked ally.

Local evidence folder `D:\Vesper Private Training\verification\health-check-9d3b7e33cdf94458b1a1feb146551e35`.

### Battlerites

Passing Note: peer-observed movement measured 4.80 and 4.00 units/s for actors 200 and 202.
Passing Note expiry: peer-observed movement measured 4.00 and 4.00 units/s for actors 200 and 202.
Quickstep: peer-observed movement measured 4.00 and 5.00 units/s for actors 200 and 202.
Both clients received mark lifetimes of 330 and 270 ticks. The post-nine-second probe retained only actor 200's mark, and the post-eleven-second probe retained neither.

Local evidence folder `D:\Vesper Private Training\verification\health-check-c7fba8836cc14f038a07d2c834eeffba`.

### Ring the Echo and Backbeat

Client 1 observed EchoStep, RingEcho, EchoRelease, Backbeat and HP 60 -> 52 -> 40
Client 2 observed EchoStep, RingEcho, EchoRelease, Backbeat and HP 60 -> 52 -> 40

Local evidence folder `D:\Vesper Private Training\verification\health-check-33eb7e43ce0846e2a17cf2aeb0c82532`.

## Champion data and art

Both clients registered Vesper and all 17 new native records. Original retail network indices occupy 0–11824. Vesper occupies index 11825. The game resolved all seven base slots, both EX abilities and the character's 512 px portrait. The native character view hosts the custom mesh, 20-bone rig and 13 clips. The local spell HUD loads 12 custom icons.

## Package and launchers

Normal Host Duel and Join launchers assigned both players on 192.168.1.188. D:\Vesper Bellkeeper\private\sessions\533a38c1ba3f461284f0a357759d5bc9\host.txt

The joining copy was installed from the ZIP without a Training recording. The host supplied the scene.

The model source and animation clips are in the Bellkeeper Art Pack. Edit or replace the portrait and spell PNGs in the kit's VesperArt folder. The installed Rebuild and Pack scripts rebuild and export the private game changes.

Both clients read the item-properties document from the installed game files. The private service configuration uses disk or loopback destinations. The two native portrait rows showed Vesper, and their final health readouts matched 182 and 0 in the game simulation.

A separate solo run over loopback produced three damaging Chimes and one successful Death Knell. The native dummy's health progressed from 60 to 52, 44, 36 and 0. The client captured both cast animations.

Solo evidence folder `D:\Vesper Private Training\verification\health-check-6da077c4fc454a0193b7544bed352f80`.

Private Training Kit SHA-256 `85cf5766a3b2ef24c4da40518b1dd82425d8d240ea630c7a89a8b9415a37dbf5`.
