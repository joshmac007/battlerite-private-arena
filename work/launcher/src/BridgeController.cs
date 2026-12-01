using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BattleriteArenaLauncher
{
    public class BridgeController : IDisposable
    {
        readonly LauncherConfig _config;
        readonly GameBrowserService _browser;
        readonly MatchRunner _matchRunner;
        readonly LobbyServer _lobbyServer;
        readonly LobbyClient _lobbyClient;
        readonly GitHubUpdater _updater;
        readonly Action<string, object> _emitEvent;
        readonly Func<string> _browseFolderDialog;
        readonly Action<string> _copyClipboard;
        readonly Action _requestExit;

        List<ChampionInfo> _roster;
        UpdateCheckResult _lastUpdateCheck;

        public BridgeController(
            LauncherConfig config,
            Action<string, object> emitEvent,
            Func<string> browseFolderDialog,
            Action<string> copyClipboard,
            Action requestExit)
        {
            _config = config;
            _emitEvent = emitEvent ?? ((e, d) => { });
            _browseFolderDialog = browseFolderDialog;
            _copyClipboard = copyClipboard;
            _requestExit = requestExit;

            _roster = SteamMetadataExtractor.LoadEnrichedRoster(_config);
            _matchRunner = new MatchRunner(_config);
            _lobbyServer = new LobbyServer(_config, _matchRunner, _roster);
            _lobbyClient = new LobbyClient(_config, _matchRunner);
            _browser = new GameBrowserService(_config);
            _updater = new GitHubUpdater(_config);

            _browser.SetHostedLobbyProvider(() => _lobbyServer.GetBeaconSummary());
            _browser.LobbiesChanged += lobbies => _emitEvent("lobbiesChanged", lobbies);
            _lobbyServer.StateChanged += state => _emitEvent("lobbyState", state);
            _lobbyClient.StateChanged += state => _emitEvent("lobbyState", state);
            _lobbyClient.Disconnected += reason => _emitEvent("lobbyDisconnected", new { reason });
            _matchRunner.StatusChanged += (status, detail) => _emitEvent("matchStatus", new { status, detail });
            _updater.ProgressChanged += (msg, pct) => _emitEvent("updateProgress", new { message = msg, percent = pct });

            _browser.Start();
        }

        public async Task<object> HandleRpcAsync(string method, Dictionary<string, object> p)
        {
            p = p ?? new Dictionary<string, object>();

            switch (method)
            {
                case "getBootstrap":
                    return new Dictionary<string, object>
                    {
                        { "appName", LauncherConstants.AppName },
                        { "version", LauncherConstants.LauncherVersion },
                        { "githubUrl", "https://github.com/" + LauncherConstants.GitHubOwner + "/" + LauncherConstants.GitHubRepo },
                        { "settings", _config.Settings },
                        { "install", SteamLocator.GetInstallStatus(_config) },
                        { "network", NetworkDoctor.RunDiagnostics(_config) },
                        { "roster", _roster },
                        { "loadouts", _config.Loadouts },
                        { "squad", _config.Squad },
                        { "lobbies", _browser.GetLobbies() },
                        { "lobbyState", GetActiveLobbyState() },
                        { "sessions", _matchRunner.GetRecentSessions() }
                    };

                case "refreshDiagnostics":
                    return new Dictionary<string, object>
                    {
                        { "install", SteamLocator.GetInstallStatus(_config) },
                        { "network", NetworkDoctor.RunDiagnostics(_config) }
                    };

                case "saveSettings":
                    var updated = JsonUtil.Deserialize<LauncherSettings>(JsonUtil.Serialize(p["settings"]));
                    _config.SaveSettings(updated);
                    return _config.Settings;

                case "saveLoadout":
                    var loadout = JsonUtil.Deserialize<SavedLoadout>(JsonUtil.Serialize(p["loadout"]));
                    return _config.SaveLoadout(loadout);

                case "deleteLoadout":
                    return _config.DeleteLoadout(JsonUtil.GetString(p, "id"));

                case "addSquadPeer":
                    var peer = new SquadPeer
                    {
                        name = JsonUtil.GetString(p, "name"),
                        ip = JsonUtil.GetString(p, "ip"),
                        port = JsonUtil.GetInt(p, "port", _config.Settings.lobbyPort)
                    };
                    var squadList = _config.UpsertSquadPeer(peer);
                    _browser.ProbeNow(peer.ip, peer.port);
                    return squadList;

                case "removeSquadPeer":
                    return _config.RemoveSquadPeer(JsonUtil.GetString(p, "ip"));

                case "probeLobbies":
                    _browser.ProbeNow(JsonUtil.GetString(p, "ip", null));
                    return _browser.GetLobbies();

                case "testPeer":
                    return await Task.Run(() => NetworkDoctor.TestPeerReachability(
                        JsonUtil.GetString(p, "ip"),
                        JsonUtil.GetInt(p, "port", _config.Settings.lobbyPort)));

                case "fixFirewall":
                    string fwMsg = "";
                    bool fwOk = await Task.Run(() => NetworkDoctor.AddFirewallRulesElevated(_config, out fwMsg));
                    return new Dictionary<string, object>
                    {
                        { "ok", fwOk },
                        { "message", fwMsg },
                        { "network", NetworkDoctor.RunDiagnostics(_config) }
                    };

                case "hostLobby":
                    _lobbyClient.Disconnect();
                    return _lobbyServer.StartLobby(
                        JsonUtil.GetString(p, "lobbyName"),
                        JsonUtil.GetInt(p, "teamSize", 2),
                        JsonUtil.GetString(p, "bindIp"),
                        _config.Settings.lobbyPort,
                        _config.Settings.gamePort,
                        JsonUtil.GetBool(p, "blindPick"),
                        JsonUtil.GetString(p, "password"));

                case "joinLobby":
                    _lobbyServer.StopLobby();
                    var rawInvite = JsonUtil.GetString(p, "invite");
                    string targetIp = JsonUtil.GetString(p, "hostIp");
                    int targetPort = JsonUtil.GetInt(p, "lobbyPort", _config.Settings.lobbyPort);
                    if (!string.IsNullOrWhiteSpace(rawInvite))
                    {
                        string parsedIp; int parsedPort;
                        if (!LobbyClient.TryParseInvite(rawInvite, out parsedIp, out parsedPort))
                            throw new ArgumentException("Could not parse invite code. Expected format like BRA@25.1.2.3:54374 or 25.1.2.3");
                        targetIp = parsedIp;
                        targetPort = parsedPort;
                    }
                    return await _lobbyClient.ConnectAsync(targetIp, targetPort, JsonUtil.GetString(p, "password"));

                case "leaveLobby":
                    if (_lobbyServer.IsHosting) _lobbyServer.StopLobby();
                    if (_lobbyClient.IsConnected) _lobbyClient.Disconnect();
                    return new { ok = true };

                case "pickChampion":
                    var champ = JsonUtil.GetString(p, "champion");
                    var rites = JsonUtil.GetStringList(p, "rites");
                    if (_lobbyServer.IsHosting) _lobbyServer.HostPickChampion(champ, rites);
                    else if (_lobbyClient.IsConnected) _lobbyClient.PickChampion(champ, rites);
                    return GetActiveLobbyState();

                case "setReady":
                    var ready = JsonUtil.GetBool(p, "ready");
                    if (_lobbyServer.IsHosting) _lobbyServer.HostToggleReady(ready);
                    else if (_lobbyClient.IsConnected) _lobbyClient.SetReady(ready);
                    return GetActiveLobbyState();

                case "claimSeat":
                    var idx = JsonUtil.GetInt(p, "seatIndex", -1);
                    if (_lobbyServer.IsHosting) _lobbyServer.HostClaimSeat(idx);
                    else if (_lobbyClient.IsConnected) _lobbyClient.ClaimSeat(idx);
                    return GetActiveLobbyState();

                case "sendChat":
                    var txt = JsonUtil.GetString(p, "text");
                    if (_lobbyServer.IsHosting) _lobbyServer.HostSendChat(txt);
                    else if (_lobbyClient.IsConnected) _lobbyClient.SendChat(txt);
                    return new { ok = true };

                case "setBot":
                    _lobbyServer.HostSetBot(
                        JsonUtil.GetInt(p, "seatIndex", -1),
                        JsonUtil.GetBool(p, "add"),
                        JsonUtil.GetString(p, "champion"));
                    return GetActiveLobbyState();

                case "setBotChampion":
                    _lobbyServer.HostSetBotChampion(
                        JsonUtil.GetInt(p, "seatIndex", -1),
                        JsonUtil.GetString(p, "champion"),
                        JsonUtil.GetStringList(p, "rites"));
                    return GetActiveLobbyState();

                case "setBlindPick":
                    _lobbyServer.HostSetBlindPick(JsonUtil.GetBool(p, "blindPick"));
                    return GetActiveLobbyState();

                case "shuffleTeams":
                    _lobbyServer.HostShuffleTeams();
                    return GetActiveLobbyState();

                case "kickPlayer":
                    _lobbyServer.HostKickPlayer(JsonUtil.GetString(p, "playerId"));
                    return GetActiveLobbyState();

                case "startMatch":
                    return await _lobbyServer.HostStartMatchAsync();

                case "startPractice":
                    await _matchRunner.StartSoloPracticeAsync(
                        JsonUtil.GetInt(p, "teamSize", 1),
                        JsonUtil.GetString(p, "champion", "Ashka"),
                        JsonUtil.GetStringList(p, "rites"),
                        JsonUtil.GetStringList(p, "botChampions"),
                        CancellationToken.None);
                    return new { ok = true };

                case "stopMatch":
                    _matchRunner.StopAll();
                    if (_lobbyServer.IsHosting) _lobbyServer.ReturnToLobby();
                    return new { ok = true };

                case "checkUpdates":
                    _lastUpdateCheck = await _updater.CheckForUpdatesAsync(JsonUtil.GetString(p, "channel", null));
                    return _lastUpdateCheck;

                case "applyUpdate":
                    var manifest = _lastUpdateCheck != null ? _lastUpdateCheck.manifest : null;
                    if (manifest == null)
                    {
                        var check = await _updater.CheckForUpdatesAsync();
                        manifest = check.manifest;
                    }
                    if (manifest == null) throw new InvalidOperationException("No release manifest available to install.");
                    var updateRes = await _updater.ApplyUpdateAsync(manifest, true);
                    _roster = SteamMetadataExtractor.LoadEnrichedRoster(_config, true);
                    _emitEvent("rosterUpdated", _roster);
                    if (updateRes.ContainsKey("needsRestart") && (bool)updateRes["needsRestart"] && _requestExit != null)
                        _requestExit();
                    return updateRes;

                case "archiveReplays":
                    int count = await Task.Run(() => _matchRunner.ArchiveNewReplays());
                    return new Dictionary<string, object>
                    {
                        { "copied", count },
                        { "install", SteamLocator.GetInstallStatus(_config) }
                    };

                case "exportBugReport":
                    var zipPath = await Task.Run(() => _matchRunner.ExportBugReportZip(JsonUtil.GetString(p, "sessionId", null)));
                    try { Process.Start("explorer.exe", "/select,\"" + zipPath + "\""); } catch { }
                    return new { path = zipPath };

                case "openFolder":
                    var kind = JsonUtil.GetString(p, "kind");
                    var dir = kind == "replays" ? _config.ReplaysArchiveDir
                            : kind == "sessions" ? _config.SessionsDir
                            : _config.InstallRoot;
                    Directory.CreateDirectory(dir);
                    Process.Start("explorer.exe", "\"" + dir + "\"");
                    return new { ok = true };

                case "openUrl":
                    var url = JsonUtil.GetString(p, "url");
                    if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                        url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    return new { ok = true };

                case "copyClipboard":
                    if (_copyClipboard != null) _copyClipboard(JsonUtil.GetString(p, "text"));
                    return new { ok = true };

                case "browseSteamFolder":
                    var picked = _browseFolderDialog != null ? _browseFolderDialog() : "";
                    if (!string.IsNullOrEmpty(picked))
                    {
                        _config.Settings.steamInstallPath = picked;
                        _config.SaveSettings(_config.Settings);
                        _roster = SteamMetadataExtractor.LoadEnrichedRoster(_config, true);
                    }
                    return new Dictionary<string, object>
                    {
                        { "steamPath", picked },
                        { "install", SteamLocator.GetInstallStatus(_config) },
                        { "roster", _roster }
                    };

                case "repairInstall":
                    return await RunRepairScriptAsync();

                default:
                    throw new NotSupportedException("Unknown RPC method: " + method);
            }
        }

        async Task<Dictionary<string, object>> RunRepairScriptAsync()
        {
            var script = Path.Combine(_config.InstallRoot, "InstallSimArena.ps1");
            if (!File.Exists(script))
                throw new FileNotFoundException("InstallSimArena.ps1 not found in " + _config.InstallRoot);

            var steam = SteamLocator.FindBattleriteInstall(_config.Settings.steamInstallPath);
            if (string.IsNullOrEmpty(steam))
                throw new InvalidOperationException("Steam Battlerite folder not found. Select it in Settings first.");

            return await Task.Run(() =>
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -SteamInstall \"" + steam + "\"",
                    WorkingDirectory = _config.InstallRoot,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    var stdout = p.StandardOutput.ReadToEnd();
                    var stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    if (p.ExitCode != 0)
                        throw new InvalidOperationException("Repair failed: " + (string.IsNullOrWhiteSpace(stderr) ? stdout : stderr));
                    return new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "output", stdout.Trim() },
                        { "install", SteamLocator.GetInstallStatus(_config) }
                    };
                }
            });
        }

        LobbyState GetActiveLobbyState()
        {
            if (_lobbyServer.IsHosting) return _lobbyServer.CurrentState;
            if (_lobbyClient.IsConnected) return _lobbyClient.CurrentState;
            return null;
        }

        public void Dispose()
        {
            _browser.Dispose();
            _lobbyServer.Dispose();
            _lobbyClient.Dispose();
            _matchRunner.Dispose();
        }
    }
}
