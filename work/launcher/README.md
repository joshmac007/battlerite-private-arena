# Battlerite Private Arena — Installer, Launcher & Game Browser

A complete Windows desktop suite for installing, updating, hosting, discovering, and playing private Battlerite Arena matches with friends over **Hamachi**, **Tailscale**, **Radmin VPN**, **ZeroTier**, or **LAN**.

## Components

| Component | Path | What it does |
| :--- | :--- | :--- |
| **Desktop Launcher** | [src/](src/) + [ui/](ui/) | C# (.NET Framework 4.7.2) + Microsoft Edge WebView2 + React/Vite app. Zero runtime install required on Windows 10/11. |
| **Windows GUI Installer** | [installer/SetupProgram.cs](installer/SetupProgram.cs) | Single-file `BattleriteArenaSetup.exe` (~90 KB). Detects Steam Battlerite build `25058153`, validates install folder outside Steam/Program Files, downloads latest GitHub release (or installs offline), copies/patches private client, adds Windows Firewall rules (UDP 54373 & UDP/TCP 54374), registers `bra://` links, shortcuts, and Add/Remove Programs uninstaller. |
| **Build Script** | [build_launcher.ps1](build_launcher.ps1) | Fetches WebView2 NuGet DLLs if needed, builds the React/Vite UI, compiles `BattleriteArenaLauncher.exe` + `BattleriteArenaSetup.exe`, and optionally runs the integration test suite (`-Test`). |
| **Release Publisher** | [publish_release.ps1](publish_release.ps1) | Builds/packages `BattleriteArenaSetup.exe`, `manifest.json`, `launcher.zip`, `kit-sim.zip`, `kit-client.zip`, and `champion-roster.json`, and optionally uploads to GitHub Releases via `gh release create` (`-Publish`). |
| **Integration Tests** | [tests/LauncherTests.cs](tests/LauncherTests.cs) | Automated tests for Steam metadata extraction, invite/URI parsing, live UDP Game Browser + RTT ping, multi-client Lobby (password, Blind Pick, seat swap, AI Bot fill, chat, synchronized launch, rematch), GitHub Releases updater (channels, delta skip, SHA-256 tamper rejection), and Bug Report ZIP export. |

## Features

- **GitHub Releases Auto-Updater**: Links to `joshmac007/battlerite-private-arena` Releases. Compares SHA-256 payload hashes so updates only download changed mod/host files (~1–5 MB) and never re-copy the 2.5 GB Steam client. Supports **Stable** and **Experimental** channels plus automatic launcher self-update.
- **3-Layer Hamachi Game Browser**:
  1. **Hamachi-bound UDP Broadcast Beacon** (`UDP 54374` bound per active NIC to `25.255.255.255` + `255.255.255.255`).
  2. **Squad Book + Auto-Discovered Hamachi Peers** (`hamachi-2-cli` / ARP neighbor table) probed directly via unicast UDP with live **RTT ping** measurement.
  3. **Direct Invite / URI Links** (`BRA@25.x.x.x:54374`, `bra://join/25.x.x.x:54374`, or raw IP).
- **Pre-Match Lobby & Champion Select**:
  - Host runs a TCP JSON lobby server (`TCP 54374`) for **1v1 / 2v2 / 3v3**.
  - Players claim/swap Team 1 vs Team 2 seats, pick from all **28 retail champions + custom champions** (with titles, bios, abilities, and battlerite descriptions extracted locally from Steam's `Gameplay.go.bin` + `English.ini`), build & save **5-battlerite loadout presets**, toggle **Open vs Blind Pick**, add **AI Bots** to empty seats, chat, and ready up.
  - Synchronized match launch uses `DATAHOST_SEAT_IPS` (simultaneous launch across distinct Hamachi IPs) or automatic sequential fallback when multiple local clients share one IP.
  - Automatically returns everyone to the lobby when the match ends for instant rematches.
- **Solo Practice vs AI Bots**: Launch 1v1 / 2v2 / 3v3 locally against host-side sim bots (`DATAHOST_BOT_SEATS`) with zero extra Battlerite windows.
- **Network Doctor & Dev Loop**: Hamachi status pill, one-click Windows Firewall rule fix (`profile=any`), peer reachability tester, automatic `.clientreplay` archiver (prevents retail's 50-file eviction), and one-click **Export Bug Report (.zip)**.

## Build & Test

```powershell
# Build UI, Launcher, Setup.exe, and run all automated integration tests
powershell -NoProfile -ExecutionPolicy Bypass -File work\launcher\build_launcher.ps1 -Test
```

## Publish a GitHub Release

1. Ensure the repository (`joshmac007/battlerite-private-arena`) is public so friends can download releases without authentication:
   ```powershell
   gh repo edit joshmac007/battlerite-private-arena --visibility public --accept-visibility-change-consequences
   ```
2. Build and publish a release (builds a fresh sim host, launcher, installer, `manifest.json`, and uploads all assets):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File work\launcher\publish_release.ps1 -Version 1.0.0 -Publish
   ```
3. Share the `BattleriteArenaSetup.exe` link from GitHub Releases with friends!
