using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BattleriteArenaLauncher;

static class LauncherTests
{
    static int _passed;
    static int _failed;

    static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception("ASSERTION FAILED: " + message);
    }

    static async Task RunTest(string name, Func<Task> body)
    {
        try
        {
            await body();
            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine("[FAIL] " + name + ": " + ex.Message);
        }
    }

    static int GetFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    static string MakeTempDir(string tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bra-test-" + tag + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        return dir;
    }

    static int Main()
    {
        RunAll().GetAwaiter().GetResult();
        Console.WriteLine("\nSummary: {0} passed, {1} failed", _passed, _failed);
        return _failed == 0 ? 0 : 1;
    }

    static async Task RunAll()
    {
        await RunTest("1. SteamLocator & Enriched Champion Metadata", async () =>
        {
            var errSteam = SteamLocator.ValidateInstallFolder(@"C:\Program Files\BattleriteArena");
            Assert(!string.IsNullOrEmpty(errSteam), "Program Files should be rejected");
            var errOk = SteamLocator.ValidateInstallFolder(@"C:\Games\Battlerite Private Arena");
            Assert(string.IsNullOrEmpty(errOk), "C:\\Games\\Battlerite Private Arena should be accepted: " + errOk);

            var tmp = MakeTempDir("meta");
            try
            {
                var repoRoster = Path.GetFullPath(@"work\arena-native\friend\champion-roster.json");
                File.Copy(repoRoster, Path.Combine(tmp, "champion-roster.json"), true);
                var cfg = new LauncherConfig(tmp);
                var roster = SteamMetadataExtractor.LoadEnrichedRoster(cfg, true);
                Assert(roster.Count >= 28, "Expected at least 28 champions, got " + roster.Count);
                var ashka = roster.First(c => c.name == "Ashka");
                Assert(ashka.role == "Ranged", "Ashka should be Ranged");
                Assert(ashka.battlerites.Count >= 14, "Ashka should have battlerites");
                if (!string.IsNullOrEmpty(SteamLocator.FindBattleriteInstall()))
                {
                    Assert(ashka.title == "The Molten Fury", "Expected Ashka title 'The Molten Fury', got '" + ashka.title + "'");
                    Assert(ashka.abilities.Count == 7, "Expected 7 Ashka abilities, got " + ashka.abilities.Count);
                    Assert(ashka.battlerites.Any(r => !string.IsNullOrEmpty(r.description)), "Expected localized battlerite descriptions");
                }
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
            await Task.CompletedTask;
        });

        await RunTest("2. Invite / URI Parsing & Network Classification", async () =>
        {
            string ip; int port;
            Assert(LobbyClient.TryParseInvite("BRA@25.12.34.56:54374", out ip, out port) && ip == "25.12.34.56" && port == 54374, "BRA@ parse");
            Assert(LobbyClient.TryParseInvite("bra://join/25.99.1.2:55000", out ip, out port) && ip == "25.99.1.2" && port == 55000, "bra:// parse with port");
            Assert(LobbyClient.TryParseInvite("bra://join/25.99.1.2", out ip, out port) && ip == "25.99.1.2" && port == 54374, "bra:// parse default port");
            Assert(LobbyClient.TryParseInvite("100.80.1.5", out ip, out port) && ip == "100.80.1.5", "raw IP parse");
            Assert(!LobbyClient.TryParseInvite("not-an-invite", out ip, out port), "invalid invite rejected");

            Assert(NetworkDoctor.ClassifyIp("25.10.20.30") == "Hamachi", "25.x = Hamachi");
            Assert(NetworkDoctor.ClassifyIp("26.10.20.30") == "Radmin", "26.x = Radmin");
            Assert(NetworkDoctor.ClassifyIp("100.80.1.5") == "Tailscale", "100.64+ = Tailscale");
            Assert(NetworkDoctor.ClassifyIp("192.168.1.50") == "LAN", "192.168 = LAN");
            Assert(NetworkDoctor.ComputeBroadcastAddress(IPAddress.Parse("25.14.88.1"), IPAddress.Parse("255.0.0.0")) == "25.255.255.255", "Hamachi broadcast");
            await Task.CompletedTask;
        });

        await RunTest("3. Live UDP Game Browser Discovery & RTT Measurement", async () =>
        {
            var tmpHost = MakeTempDir("browser-host");
            var tmpGuest = MakeTempDir("browser-guest");
            try
            {
                var hostCfg = new LauncherConfig(tmpHost);
                var guestCfg = new LauncherConfig(tmpGuest);
                var roster = new List<ChampionInfo> { new ChampionInfo { name = "Ashka", @default = new List<string> { "HeatUpgrade" } } };

                int hostUdp = GetFreePort();
                int guestUdp = GetFreePort();
                int lobbyTcp = GetFreePort();

                using (var hostRunner = new MatchRunner(hostCfg))
                using (var server = new LobbyServer(hostCfg, hostRunner, roster, suppressAutoLaunch: true))
                using (var hostBrowser = new GameBrowserService(hostCfg, hostUdp))
                using (var guestBrowser = new GameBrowserService(guestCfg, guestUdp))
                {
                    server.StartLobby("Hamachi Night 2v2", 2, "127.0.0.1", lobbyTcp, 54373, false, "");
                    hostBrowser.SetHostedLobbyProvider(() => server.GetBeaconSummary());
                    hostBrowser.Start();
                    guestBrowser.Start();

                    var foundTcs = new TaskCompletionSource<LobbySummary>();
                    guestBrowser.LobbiesChanged += list =>
                    {
                        var hit = list.FirstOrDefault(x => x.lobbyName == "Hamachi Night 2v2");
                        if (hit != null) foundTcs.TrySetResult(hit);
                    };

                    guestBrowser.SendProbe("127.0.0.1", hostUdp);
                    var completed = await Task.WhenAny(foundTcs.Task, Task.Delay(3000));
                    Assert(completed == foundTcs.Task, "Guest browser did not receive BRA_PONG within 3s");
                    var found = foundTcs.Task.Result;
                    Assert(found.teamSize == 2 && found.maxPlayers == 4, "Lobby metadata mismatch");
                    Assert(found.pingMs >= 1, "Expected positive RTT pingMs, got " + found.pingMs);
                }
            }
            finally
            {
                try { Directory.Delete(tmpHost, true); } catch { }
                try { Directory.Delete(tmpGuest, true); } catch { }
            }
        });

        await RunTest("4. Multi-Client Lobby (Password, Blind Pick, Seat Swap, Bot, Chat, Synchronized Launch, Rematch)", async () =>
        {
            var tmpHost = MakeTempDir("lobby-host");
            var tmpG1 = MakeTempDir("lobby-g1");
            var tmpG2 = MakeTempDir("lobby-g2");
            try
            {
                var hostCfg = new LauncherConfig(tmpHost); hostCfg.Settings.playerName = "Josh";
                var g1Cfg = new LauncherConfig(tmpG1); g1Cfg.Settings.playerName = "Alex";
                var g2Cfg = new LauncherConfig(tmpG2); g2Cfg.Settings.playerName = "Sam";
                var roster = new List<ChampionInfo>
                {
                    new ChampionInfo { name = "Ashka", @default = new List<string> { "HeatUpgrade" } },
                    new ChampionInfo { name = "Jade", @default = new List<string> { "GunslingerUpgrade" } },
                    new ChampionInfo { name = "Alysia", @default = new List<string> { "BlizzardUpgrade" } },
                    new ChampionInfo { name = "Croak", @default = new List<string> { "MomentumUpgrade" } }
                };

                int lobbyPort = GetFreePort();
                using (var hostRunner = new MatchRunner(hostCfg))
                using (var server = new LobbyServer(hostCfg, hostRunner, roster, suppressAutoLaunch: true))
                using (var c1 = new LobbyClient(g1Cfg, null, suppressAutoLaunch: true))
                using (var c2 = new LobbyClient(g2Cfg, null, suppressAutoLaunch: true))
                {
                    server.StartLobby("Friday 2v2", 2, "127.0.0.1", lobbyPort, 54373, blindPick: true, password: "arena");

                    // Wrong password must fail
                    bool rejected = false;
                    try { await c1.ConnectAsync("127.0.0.1", lobbyPort, "wrong"); }
                    catch (InvalidOperationException) { rejected = true; }
                    Assert(rejected, "Wrong password should be rejected");

                    // Correct password succeeds for both guests
                    var s1 = await c1.ConnectAsync("127.0.0.1", lobbyPort, "arena");
                    var s2 = await c2.ConnectAsync("127.0.0.1", lobbyPort, "arena");

                    // Blind Pick check: Guest 1 (Seat 1, Team 2) must see Host (Seat 0, Team 1) as "Hidden"
                    Assert(s1.seats[0].champion == "Hidden", "Blind pick should hide enemy team champion, saw: " + s1.seats[0].champion);
                    // Host sees own pick unmasked
                    Assert(server.CurrentState.seats[0].champion == "Ashka", "Host should see own pick");

                    // Guest 1 picks Croak + MomentumUpgrade & readies up; Guest 2 picks Alysia & moves to Seat 3 (Team 2)
                    c1.PickChampion("Croak", new List<string> { "MomentumUpgrade" });
                    c1.SetReady(true);
                    c2.ClaimSeat(3);
                    c2.PickChampion("Alysia", new List<string> { "BlizzardUpgrade", "IceBreakerUpgrade" });
                    c2.SetReady(true);
                    c2.SendChat("gl hf!");

                    // Wait briefly for TCP messages to settle
                    await Task.Delay(250);

                    // Seat 2 (Team 1) is now empty -> Host adds an AI Bot to Seat 2
                    server.HostSetBot(2, true, "Jade");
                    server.HostToggleReady(true);
                    await Task.Delay(150);

                    var st = server.CurrentState;
                    Assert(st.seats[2].occupiedBy == "bot" && st.seats[2].champion == "Jade", "Bot should occupy Seat 2");
                    Assert(st.seats[3].playerName == "Sam" && st.seats[3].champion == "Hidden",
                        "Under Blind Pick, Host (Team 1) must see Sam (Team 2) masked as Hidden, saw: " + st.seats[3].champion);
                    Assert(c2.CurrentState.seats[3].champion == "Alysia", "Sam should see own Alysia pick");
                    Assert(c1.CurrentState.seats[3].champion == "Alysia", "Alex (Team 2 teammate) should see Sam's Alysia pick");
                    Assert(st.chat.Any(m => m.sender == "Sam" && m.text == "gl hf!"), "Chat message should be delivered");

                    // Synchronized launch delivers LAUNCH to both guests and unmasks all champions
                    var l1 = new TaskCompletionSource<Dictionary<string, object>>();
                    var l2 = new TaskCompletionSource<Dictionary<string, object>>();
                    c1.LaunchReceived += m => l1.TrySetResult(m);
                    c2.LaunchReceived += m => l2.TrySetResult(m);

                    var launchMeta = await server.HostStartMatchAsync();
                    Assert(server.CurrentState.seats[3].champion == "Alysia", "After launch, Blind Pick must unmask Sam as Alysia");
                    Assert(await Task.WhenAny(Task.WhenAll(l1.Task, l2.Task), Task.Delay(3000)) != null && l1.Task.IsCompleted && l2.Task.IsCompleted,
                        "Both guests must receive LAUNCH packet");

                    var rosterStr = Convert.ToString(launchMeta["roster"]);
                    Assert(rosterStr.Contains("Ashka+HeatUpgrade") && rosterStr.Contains("Croak+MomentumUpgrade") &&
                           rosterStr.Contains("Jade+GunslingerUpgrade") && rosterStr.Contains("Alysia+BlizzardUpgrade+IceBreakerUpgrade"),
                        "Compiled roster mismatch: " + rosterStr);

                    // Rematch return resets human ready flags
                    server.ReturnToLobby();
                    Assert(server.CurrentState.status == "lobby", "Lobby should return to lobby state");
                    Assert(!server.CurrentState.seats[0].ready && server.CurrentState.seats[2].ready, "Humans unready, bot stays ready");
                }
            }
            finally
            {
                try { Directory.Delete(tmpHost, true); } catch { }
                try { Directory.Delete(tmpG1, true); } catch { }
                try { Directory.Delete(tmpG2, true); } catch { }
            }
        });

        await RunTest("5. GitHub Releases Auto-Updater (Channels, Delta Skip, SHA-256 Verify, Tamper Reject)", async () =>
        {
            var tmpInst = MakeTempDir("upd-inst");
            var tmpSrv = MakeTempDir("upd-srv");
            int port = GetFreePort();
            var baseUrl = "http://127.0.0.1:" + port;

            // Create real kit-sim.zip and champion-roster.json payloads
            var simStage = Path.Combine(tmpSrv, "sim");
            Directory.CreateDirectory(simStage);
            File.WriteAllText(Path.Combine(simStage, "MixedArenaHost.exe"), "FAKE-SIM-HOST-V120");
            File.WriteAllText(Path.Combine(simStage, "DataHost.Core.dll"), "FAKE-DLL-V120");
            var simZipPath = Path.Combine(tmpSrv, "kit-sim.zip");
            ZipFile.CreateFromDirectory(simStage, simZipPath);
            var simSha = JsonUtil.Sha256File(simZipPath);

            var rosterPath = Path.Combine(tmpSrv, "champion-roster.json");
            File.WriteAllText(rosterPath, "{\"champions\":[{\"name\":\"Ashka\"}]}");
            var rosterSha = JsonUtil.Sha256File(rosterPath);

            var stableManifest = new ReleaseManifest
            {
                version = "1.2.0",
                tag = "v1.2.0",
                channel = "stable",
                simHash = "AABBCCDDEEFF",
                releaseNotes = "Stable update notes",
                payloads = new List<ReleasePayloadItem>
                {
                    new ReleasePayloadItem { name = "kit-sim.zip", url = baseUrl + "/dl/kit-sim.zip", sha256 = simSha, size = new FileInfo(simZipPath).Length, target = "kit-sim" },
                    new ReleasePayloadItem { name = "champion-roster.json", url = baseUrl + "/dl/champion-roster.json", sha256 = rosterSha, size = new FileInfo(rosterPath).Length, target = "roster" }
                }
            };
            var betaManifest = new ReleaseManifest
            {
                version = "2.0.0-beta.1",
                tag = "v2.0.0-beta.1",
                channel = "experimental",
                releaseNotes = "Experimental Korva preview",
                payloads = new List<ReleasePayloadItem>()
            };

            bool serveTampered = false;
            var listener = new HttpListener();
            listener.Prefixes.Add(baseUrl + "/");
            listener.Start();
            var cts = new CancellationTokenSource();
            var srvTask = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    try
                    {
                        var ctx = await listener.GetContextAsync();
                        var path = ctx.Request.Url.AbsolutePath;
                        byte[] body;
                        if (path.EndsWith("/releases"))
                        {
                            var releases = new object[]
                            {
                                new Dictionary<string, object>
                                {
                                    { "tag_name", "v2.0.0-beta.1" }, { "draft", false }, { "prerelease", true },
                                    { "body", "Beta notes" }, { "html_url", baseUrl + "/beta" }, { "published_at", "2026-12-01T00:00:00Z" },
                                    { "assets", new object[] { new Dictionary<string, object> { { "name", "manifest.json" }, { "browser_download_url", baseUrl + "/dl/beta-manifest.json" } } } }
                                },
                                new Dictionary<string, object>
                                {
                                    { "tag_name", "v1.2.0" }, { "draft", false }, { "prerelease", false },
                                    { "body", "Stable notes" }, { "html_url", baseUrl + "/stable" }, { "published_at", "2026-12-01T00:00:00Z" },
                                    { "assets", new object[] { new Dictionary<string, object> { { "name", "manifest.json" }, { "browser_download_url", baseUrl + "/dl/stable-manifest.json" } } } }
                                }
                            };
                            body = Encoding.UTF8.GetBytes(JsonUtil.Serialize(releases));
                        }
                        else if (path == "/dl/stable-manifest.json") body = Encoding.UTF8.GetBytes(JsonUtil.Serialize(stableManifest));
                        else if (path == "/dl/beta-manifest.json") body = Encoding.UTF8.GetBytes(JsonUtil.Serialize(betaManifest));
                        else if (path == "/dl/kit-sim.zip") body = serveTampered ? Encoding.UTF8.GetBytes("CORRUPTED") : File.ReadAllBytes(simZipPath);
                        else if (path == "/dl/champion-roster.json") body = File.ReadAllBytes(rosterPath);
                        else { ctx.Response.StatusCode = 404; ctx.Response.Close(); continue; }

                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentLength64 = body.Length;
                        ctx.Response.OutputStream.Write(body, 0, body.Length);
                        ctx.Response.Close();
                    }
                    catch { break; }
                }
            });

            try
            {
                var cfg = new LauncherConfig(tmpInst);
                cfg.Settings.githubApiBase = baseUrl;
                var updater = new GitHubUpdater(cfg);

                // Stable channel picks v1.2.0 (skips beta prerelease)
                var stableRes = await updater.CheckForUpdatesAsync("stable");
                Assert(string.IsNullOrEmpty(stableRes.error), "Unexpected error: " + stableRes.error);
                Assert(stableRes.updateAvailable && stableRes.latestVersion == "1.2.0", "Expected stable 1.2.0, got " + stableRes.latestVersion);

                // Experimental channel picks v2.0.0-beta.1
                var expRes = await updater.CheckForUpdatesAsync("experimental");
                Assert(expRes.updateAvailable && expRes.latestVersion == "2.0.0-beta.1", "Expected beta 2.0.0-beta.1");

                // Apply stable update
                var apply1 = await updater.ApplyUpdateAsync(stableRes.manifest, allowSelfRestart: false);
                Assert((int)apply1["downloaded"] == 2 && (int)apply1["skipped"] == 0, "First apply should download 2 payloads");
                Assert(File.ReadAllText(Path.Combine(cfg.ServerSimDir, "MixedArenaHost.exe")) == "FAKE-SIM-HOST-V120", "Sim host file extracted");

                // Second apply with same manifest must delta-skip everything!
                var apply2 = await updater.ApplyUpdateAsync(stableRes.manifest, allowSelfRestart: false);
                Assert((int)apply2["downloaded"] == 0 && (int)apply2["skipped"] == 2, "Second apply should delta-skip both unchanged payloads");

                // Tampered payload must be rejected by SHA-256 check
                serveTampered = true;
                cfg.SaveInstalledManifest(new ReleaseManifest { version = "0.9.0" });
                bool tamperCaught = false;
                try { await updater.ApplyUpdateAsync(stableRes.manifest, allowSelfRestart: false); }
                catch (InvalidDataException) { tamperCaught = true; }
                Assert(tamperCaught, "Tampered payload SHA-256 mismatch must throw InvalidDataException");
            }
            finally
            {
                cts.Cancel();
                try { listener.Stop(); } catch { }
                try { Directory.Delete(tmpInst, true); } catch { }
                try { Directory.Delete(tmpSrv, true); } catch { }
            }
        });

        await RunTest("6. Config Persistence, Loadouts, Squad Book & Bug Report ZIP", async () =>
        {
            var tmp = MakeTempDir("persist");
            try
            {
                var cfg = new LauncherConfig(tmp);
                cfg.Settings.playerName = "ArenaChamp";
                cfg.Settings.windowed = true;
                cfg.SaveSettings(cfg.Settings);
                cfg.SaveLoadout(new SavedLoadout { champion = "Ashka", name = "Fireball Build", rites = new List<string> { "HeatUpgrade", "WildfireUpgrade" } });
                cfg.UpsertSquadPeer(new SquadPeer { name = "Friend1", ip = "25.44.55.66", port = 54374 });

                // Reload fresh instance from disk
                var reloaded = new LauncherConfig(tmp);
                Assert(reloaded.Settings.playerName == "ArenaChamp" && reloaded.Settings.windowed, "Settings persisted");
                Assert(reloaded.Loadouts.Count == 1 && reloaded.Loadouts[0].name == "Fireball Build", "Loadouts persisted");
                Assert(reloaded.Squad.Count == 1 && reloaded.Squad[0].network == "Hamachi", "Squad persisted with Hamachi classification");

                // Create fake session + export bug report zip
                var sess = Path.Combine(reloaded.SessionsDir, "sim-test-session");
                Directory.CreateDirectory(sess);
                File.WriteAllText(Path.Combine(sess, "host.log"), "Waiting for 2 private clients");
                var runner = new MatchRunner(reloaded);
                var zipPath = runner.ExportBugReportZip("sim-test-session");
                Assert(File.Exists(zipPath), "Bug report zip created");
                using (var z = ZipFile.OpenRead(zipPath))
                {
                    Assert(z.GetEntry("diagnostics.json") != null, "diagnostics.json in zip");
                    Assert(z.GetEntry("session/host.log") != null, "session/host.log in zip");
                }
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
            await Task.CompletedTask;
        });
    }
}
