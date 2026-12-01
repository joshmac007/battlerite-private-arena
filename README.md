# Battlerite Private Arena

Start with the [developer handoff](work/arena-native/HANDOFF.md) for playtest instructions, current roster coverage, the verification workflow and the next unfinished task.

A Windows development project for playing private 2v2 and 3v3 matches inside the Battlerite client. It targets Steam build 25058153, gameplay v410. The private host runs match rules, combat and network replication. The client renders the arena, stock champions and custom Illaoi.

## Current build

The [roster ledger](outputs/Battlerite%20-%20private%20Arena%20roster%20status.md) tracks how much of each original kit has been tested. Whole-kit parity is still in progress. The [Flash Freeze encounter](outputs/Alysia%20Flash%20Freeze%20-%20native%20encounter.json) shows which effects four local clients saw. The [gameplay clip](outputs/Battlerite%20-%20Alysia%20casts%20Flash%20Freeze.mp4) shows the same encounter.

## Development

- [Launcher & Installer](work/launcher/README.md) provides the Windows GUI installer (`BattleriteArenaSetup.exe`), GitHub Releases delta auto-updater, Hamachi/VPN/LAN Game Browser, Pre-Match Lobby with visual 28-champion + 5-battlerite selection, Solo Practice vs AI Bots, and Network/Firewall Doctor.
- [Arena host](work/arena-native/) contains the server, match rules, champion implementations and build scripts.
- [Client mod](work/native-retail/) contains native input, HUD and presentation changes, the Illaoi kit and the private-client tooling.
- [Illaoi art](work/illaoi-art/) contains the model and animation generator, icon sources and visual checks. [Runtime assets](assets/Illaoi/) contain the model data and icons used by the private client.
- [Replay tools](work/arena-native/combat/) extract retail encounters. [Room tests](work/arena-native/tests/) replay those conditions against the private simulation. [Native client tests](work/arena-native/mixed-test/) check what separate clients receive.
- [Play private 2v2](outputs/Play%20private%202v2.cmd) starts a manual playtest on the configured development PC. Choose Alysia, Illaoi, Thorn or Bakko. Three simulated clients fill the other seats.

The development scripts currently use machine-specific paths. A clean checkout requires a separately installed Steam copy of Battlerite, the private client and host build dependencies. The manual launcher expects the local test host and observer clients under `D:\Vesper Private Training\verification\arena-native`. The Python environment and downloaded toolchains are local dependencies.

The local emulator changes are preserved in [the SKYNET patch](patches/skynet-private-training.patch). The base is [Hackerprod/SKYNET-Battlerite-Server-Emulator at 3fc810b](https://github.com/Hackerprod/SKYNET-Battlerite-Server-Emulator/tree/3fc810ba069637d5811d7c4250641a64445a4f1d). Apply the patch from that checkout with `git apply --binary <path-to-patch>`.
