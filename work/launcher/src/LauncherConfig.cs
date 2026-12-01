using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BattleriteArenaLauncher
{
    public class LauncherConfig
    {
        public string InstallRoot { get; private set; }
        public string PrivateDir { get { return Path.Combine(InstallRoot, "private"); } }
        public string ClientDir { get { return Path.Combine(PrivateDir, "client"); } }
        public string ServerSimDir { get { return Path.Combine(PrivateDir, "server-sim"); } }
        public string ServerDir { get { return Path.Combine(PrivateDir, "server"); } }
        public string SessionsDir { get { return Path.Combine(PrivateDir, "sessions"); } }
        public string ReplaysArchiveDir { get { return Path.Combine(PrivateDir, "replays-archive"); } }
        public string CacheDir { get { return Path.Combine(PrivateDir, "cache"); } }
        public string ConfigDir { get { return Path.Combine(PrivateDir, "launcher-config"); } }

        public string SettingsPath { get { return Path.Combine(ConfigDir, "settings.json"); } }
        public string LoadoutsPath { get { return Path.Combine(ConfigDir, "loadouts.json"); } }
        public string SquadPath { get { return Path.Combine(ConfigDir, "squad.json"); } }
        public string InstalledManifestPath { get { return Path.Combine(ConfigDir, "installed-manifest.json"); } }

        public LauncherSettings Settings { get; private set; }
        public List<SavedLoadout> Loadouts { get; private set; }
        public List<SquadPeer> Squad { get; private set; }
        public ReleaseManifest InstalledManifest { get; private set; }

        readonly object _lock = new object();

        public LauncherConfig(string installRoot)
        {
            InstallRoot = Path.GetFullPath(installRoot).TrimEnd('\\');
            Directory.CreateDirectory(ConfigDir);
            Directory.CreateDirectory(CacheDir);
            Directory.CreateDirectory(ReplaysArchiveDir);
            LoadAll();
        }

        public static string ResolveInstallRoot(string explicitRoot = null)
        {
            if (!string.IsNullOrWhiteSpace(explicitRoot))
                return Path.GetFullPath(explicitRoot);

            var baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            // If launched from <install>\launcher\BattleriteArenaLauncher.exe, parent is <install>
            if (File.Exists(Path.Combine(baseDir, "private", "client", "Battlerite.exe")) ||
                File.Exists(Path.Combine(baseDir, "champion-roster.json")) ||
                Directory.Exists(Path.Combine(baseDir, "kit-sim")))
            {
                return baseDir;
            }
            var parent = Directory.GetParent(baseDir);
            if (parent != null && (
                File.Exists(Path.Combine(parent.FullName, "private", "client", "Battlerite.exe")) ||
                File.Exists(Path.Combine(parent.FullName, "champion-roster.json")) ||
                Directory.Exists(Path.Combine(parent.FullName, "kit-sim"))))
            {
                return parent.FullName;
            }

            // Dev checkout fallback: check D:\Battlerite Private Sim Arena if present
            const string devDefault = @"D:\Battlerite Private Sim Arena";
            if (Directory.Exists(devDefault) && File.Exists(Path.Combine(devDefault, "private", "client", "Battlerite.exe")))
                return devDefault;

            return baseDir;
        }

        public void LoadAll()
        {
            lock (_lock)
            {
                Settings = JsonUtil.ReadJsonFile(SettingsPath, () => new LauncherSettings());
                if (string.IsNullOrWhiteSpace(Settings.playerName)) Settings.playerName = Environment.UserName;
                if (string.IsNullOrWhiteSpace(Settings.githubApiBase)) Settings.githubApiBase = "https://api.github.com";
                if (Settings.gamePort <= 0) Settings.gamePort = LauncherConstants.DefaultGamePort;
                if (Settings.lobbyPort <= 0) Settings.lobbyPort = LauncherConstants.DefaultLobbyPort;

                if (string.IsNullOrWhiteSpace(Settings.steamInstallPath))
                {
                    var steamTxt = Path.Combine(PrivateDir, "steam-source.txt");
                    if (File.Exists(steamTxt))
                    {
                        try { Settings.steamInstallPath = File.ReadAllText(steamTxt).Trim(); } catch { }
                    }
                }

                Loadouts = JsonUtil.ReadJsonFile(LoadoutsPath, () => new List<SavedLoadout>());
                Squad = JsonUtil.ReadJsonFile(SquadPath, () => new List<SquadPeer>());
                InstalledManifest = JsonUtil.ReadJsonFile<ReleaseManifest>(InstalledManifestPath, () => null);
            }
        }

        public void SaveSettings(LauncherSettings updated)
        {
            lock (_lock)
            {
                if (updated == null) return;
                if (string.IsNullOrWhiteSpace(updated.playerName)) updated.playerName = Environment.UserName;
                if (updated.gamePort < 1024 || updated.gamePort > 65535) updated.gamePort = LauncherConstants.DefaultGamePort;
                if (updated.lobbyPort < 1024 || updated.lobbyPort > 65535) updated.lobbyPort = LauncherConstants.DefaultLobbyPort;
                if (string.IsNullOrWhiteSpace(updated.githubApiBase)) updated.githubApiBase = "https://api.github.com";
                Settings = updated;
                JsonUtil.WriteJsonFile(SettingsPath, Settings);
            }
        }

        public List<SavedLoadout> SaveLoadout(SavedLoadout loadout)
        {
            lock (_lock)
            {
                if (string.IsNullOrWhiteSpace(loadout.id)) loadout.id = Guid.NewGuid().ToString("N");
                if (loadout.rites == null) loadout.rites = new List<string>();
                loadout.rites = loadout.rites.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct().Take(5).ToList();
                var idx = Loadouts.FindIndex(l => l.id == loadout.id);
                if (idx >= 0) Loadouts[idx] = loadout;
                else Loadouts.Add(loadout);
                JsonUtil.WriteJsonFile(LoadoutsPath, Loadouts);
                return new List<SavedLoadout>(Loadouts);
            }
        }

        public List<SavedLoadout> DeleteLoadout(string id)
        {
            lock (_lock)
            {
                Loadouts.RemoveAll(l => l.id == id);
                JsonUtil.WriteJsonFile(LoadoutsPath, Loadouts);
                return new List<SavedLoadout>(Loadouts);
            }
        }

        public List<SquadPeer> UpsertSquadPeer(SquadPeer peer)
        {
            lock (_lock)
            {
                if (peer == null || string.IsNullOrWhiteSpace(peer.ip)) return new List<SquadPeer>(Squad);
                peer.ip = peer.ip.Trim();
                if (peer.port <= 0) peer.port = LauncherConstants.DefaultLobbyPort;
                if (string.IsNullOrWhiteSpace(peer.network)) peer.network = NetworkDoctor.ClassifyIp(peer.ip);
                var existing = Squad.FirstOrDefault(s => string.Equals(s.ip, peer.ip, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    if (!string.IsNullOrWhiteSpace(peer.name)) existing.name = peer.name.Trim();
                    existing.port = peer.port;
                    existing.network = peer.network;
                    existing.lastSeenUtc = string.IsNullOrWhiteSpace(peer.lastSeenUtc) ? DateTime.UtcNow.ToString("o") : peer.lastSeenUtc;
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(peer.name)) peer.name = peer.ip;
                    peer.lastSeenUtc = DateTime.UtcNow.ToString("o");
                    Squad.Add(peer);
                }
                JsonUtil.WriteJsonFile(SquadPath, Squad);
                return new List<SquadPeer>(Squad);
            }
        }

        public List<SquadPeer> RemoveSquadPeer(string ip)
        {
            lock (_lock)
            {
                Squad.RemoveAll(s => string.Equals(s.ip, ip, StringComparison.OrdinalIgnoreCase));
                JsonUtil.WriteJsonFile(SquadPath, Squad);
                return new List<SquadPeer>(Squad);
            }
        }

        public void SaveInstalledManifest(ReleaseManifest manifest)
        {
            lock (_lock)
            {
                InstalledManifest = manifest;
                JsonUtil.WriteJsonFile(InstalledManifestPath, manifest);
            }
        }

        public string ComputeSimBuildHash()
        {
            try
            {
                var hostExe = Path.Combine(ServerSimDir, "MixedArenaHost.exe");
                if (!File.Exists(hostExe)) return "";
                var hashesPath = Path.Combine(InstallRoot, "kit-sim", "hashes.json");
                if (File.Exists(hashesPath))
                    return JsonUtil.Sha256File(hashesPath).Substring(0, 12);
                return JsonUtil.Sha256File(hostExe).Substring(0, 12);
            }
            catch
            {
                return "";
            }
        }
    }
}
