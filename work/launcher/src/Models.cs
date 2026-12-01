using System;
using System.Collections.Generic;

namespace BattleriteArenaLauncher
{
    public static class LauncherConstants
    {
        public const string AppName = "Battlerite Private Arena";
        public const string LauncherVersion = "1.0.0";
        public const int ProtocolVersion = 1;
        public const string RequiredSteamBuild = "25058153";
        public const string GitHubOwner = "joshmac007";
        public const string GitHubRepo = "battlerite-private-arena";
        public const int DefaultGamePort = 54373;
        public const int DefaultLobbyPort = 54374;
        public const string InvitePrefix = "BRA@";
        public const string UriScheme = "bra";
        public const string FirewallRuleGame = "Battlerite Private Arena Host (UDP)";
        public const string FirewallRuleLobbyUdp = "Battlerite Private Arena Browser (UDP)";
        public const string FirewallRuleLobbyTcp = "Battlerite Private Arena Lobby (TCP)";
    }

    public class LauncherSettings
    {
        public string playerName { get; set; } = Environment.UserName;
        public string updateChannel { get; set; } = "stable"; // stable | experimental
        public bool autoCheckUpdates { get; set; } = true;
        public bool autoArchiveReplays { get; set; } = true;
        public bool soundAlerts { get; set; } = true;
        public bool windowed { get; set; } = false;
        public int screenWidth { get; set; } = 1920;
        public int screenHeight { get; set; } = 1080;
        public string preferredBindIp { get; set; } = "";
        public int gamePort { get; set; } = LauncherConstants.DefaultGamePort;
        public int lobbyPort { get; set; } = LauncherConstants.DefaultLobbyPort;
        public string steamInstallPath { get; set; } = "";
        public string githubApiBase { get; set; } = "https://api.github.com";
        public string githubToken { get; set; } = ""; // optional fallback if repo is still private
    }

    public class SquadPeer
    {
        public string name { get; set; } = "";
        public string ip { get; set; } = "";
        public int port { get; set; } = LauncherConstants.DefaultLobbyPort;
        public string network { get; set; } = "Hamachi";
        public string lastSeenUtc { get; set; } = "";
    }

    public class SavedLoadout
    {
        public string id { get; set; } = "";
        public string champion { get; set; } = "";
        public string name { get; set; } = "";
        public List<string> rites { get; set; } = new List<string>();
    }

    public class AbilityInfo
    {
        public string slot { get; set; } = "";
        public string name { get; set; } = "";
        public string description { get; set; } = "";
    }

    public class BattleriteInfo
    {
        public string name { get; set; } = "";
        public string type { get; set; } = "";
        public string slot { get; set; } = "Passive";
        public string description { get; set; } = "";
        public string category { get; set; } = "";
    }

    public class ChampionInfo
    {
        public string name { get; set; } = "";
        public int id { get; set; }
        public string folder { get; set; } = "";
        public string role { get; set; } = "Melee";
        public string title { get; set; } = "";
        public string description { get; set; } = "";
        public bool custom { get; set; }
        public string status { get; set; } = "Verified";
        public string portraitDataUrl { get; set; } = "";
        public List<string> @default { get; set; } = new List<string>();
        public List<BattleriteInfo> battlerites { get; set; } = new List<BattleriteInfo>();
        public List<AbilityInfo> abilities { get; set; } = new List<AbilityInfo>();
    }

    public class NetworkAdapterInfo
    {
        public string name { get; set; } = "";
        public string description { get; set; } = "";
        public string ip { get; set; } = "";
        public string broadcastIp { get; set; } = "";
        public string kind { get; set; } = "LAN"; // Hamachi | Tailscale | Radmin | ZeroTier | LAN
        public bool isVpn { get; set; }
        public bool recommended { get; set; }
    }

    public class NetworkDiagnostics
    {
        public List<NetworkAdapterInfo> adapters { get; set; } = new List<NetworkAdapterInfo>();
        public NetworkAdapterInfo primaryAdapter { get; set; }
        public bool hamachiConnected { get; set; }
        public string hamachiIp { get; set; } = "";
        public bool firewallGameRule { get; set; }
        public bool firewallLobbyUdpRule { get; set; }
        public bool firewallLobbyTcpRule { get; set; }
        public List<string> discoveredHamachiPeers { get; set; } = new List<string>();
    }

    public class InstallStatus
    {
        public string installRoot { get; set; } = "";
        public bool clientInstalled { get; set; }
        public bool simHostInstalled { get; set; }
        public string steamPath { get; set; } = "";
        public string steamBuild { get; set; } = "";
        public bool steamBuildMatches { get; set; }
        public string installedVersion { get; set; } = LauncherConstants.LauncherVersion;
        public string simBuildHash { get; set; } = "";
        public int archivedReplayCount { get; set; }
    }

    public class LobbySummary
    {
        public string lobbyId { get; set; } = "";
        public string lobbyName { get; set; } = "";
        public string hostName { get; set; } = "";
        public string hostIp { get; set; } = "";
        public int lobbyPort { get; set; } = LauncherConstants.DefaultLobbyPort;
        public int gamePort { get; set; } = LauncherConstants.DefaultGamePort;
        public int teamSize { get; set; } = 2;
        public int humanCount { get; set; }
        public int botCount { get; set; }
        public int maxPlayers { get; set; } = 4;
        public bool inMatch { get; set; }
        public bool hasPassword { get; set; }
        public bool blindPick { get; set; }
        public string version { get; set; } = LauncherConstants.LauncherVersion;
        public string simHash { get; set; } = "";
        public int protocolVersion { get; set; } = LauncherConstants.ProtocolVersion;
        public string networkKind { get; set; } = "Hamachi";
        public string source { get; set; } = "broadcast"; // broadcast | squad | direct
        public int pingMs { get; set; } = -1;
        public long lastSeenEpochMs { get; set; }
    }

    public class LobbySeat
    {
        public int seatIndex { get; set; } // 0..n-1; even = Team 1, odd = Team 2 (matches MixedArenaHost)
        public int team { get; set; } // 1 or 2
        public string occupiedBy { get; set; } = ""; // "human" | "bot" | "empty"
        public string playerId { get; set; } = "";
        public string playerName { get; set; } = "";
        public string playerIp { get; set; } = "";
        public bool isHost { get; set; }
        public string champion { get; set; } = "";
        public List<string> rites { get; set; } = new List<string>();
        public bool ready { get; set; }
        public int pingMs { get; set; } = -1;
        public string clientVersion { get; set; } = "";
    }

    public class ChatMessage
    {
        public string id { get; set; } = "";
        public string sender { get; set; } = "";
        public string text { get; set; } = "";
        public string timestampUtc { get; set; } = "";
        public bool system { get; set; }
    }

    public class LobbyState
    {
        public string lobbyId { get; set; } = "";
        public string lobbyName { get; set; } = "";
        public string hostName { get; set; } = "";
        public string hostIp { get; set; } = "";
        public int lobbyPort { get; set; } = LauncherConstants.DefaultLobbyPort;
        public int gamePort { get; set; } = LauncherConstants.DefaultGamePort;
        public int teamSize { get; set; } = 2;
        public bool blindPick { get; set; } = false;
        public bool hasPassword { get; set; } = false;
        public string status { get; set; } = "lobby"; // lobby | starting | in_match
        public string statusDetail { get; set; } = "";
        public string version { get; set; } = LauncherConstants.LauncherVersion;
        public string simHash { get; set; } = "";
        public string inviteCode { get; set; } = "";
        public bool isHost { get; set; }
        public string selfPlayerId { get; set; } = "";
        public List<LobbySeat> seats { get; set; } = new List<LobbySeat>();
        public List<ChatMessage> chat { get; set; } = new List<ChatMessage>();
    }

    public class ReleasePayloadItem
    {
        public string name { get; set; } = "";
        public string url { get; set; } = "";
        public string sha256 { get; set; } = "";
        public long size { get; set; }
        public string target { get; set; } = ""; // launcher | kit-sim | kit-client | roster
    }

    public class ReleaseManifest
    {
        public string version { get; set; } = "";
        public string tag { get; set; } = "";
        public string channel { get; set; } = "stable";
        public string publishedAt { get; set; } = "";
        public string requiredSteamBuild { get; set; } = LauncherConstants.RequiredSteamBuild;
        public int protocolVersion { get; set; } = LauncherConstants.ProtocolVersion;
        public string simHash { get; set; } = "";
        public string releaseNotes { get; set; } = "";
        public string htmlUrl { get; set; } = "";
        public List<ReleasePayloadItem> payloads { get; set; } = new List<ReleasePayloadItem>();
        public Dictionary<string, string> fileHashes { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public class UpdateCheckResult
    {
        public bool updateAvailable { get; set; }
        public string currentVersion { get; set; } = "";
        public string latestVersion { get; set; } = "";
        public string channel { get; set; } = "stable";
        public string releaseNotes { get; set; } = "";
        public string htmlUrl { get; set; } = "";
        public string error { get; set; } = "";
        public ReleaseManifest manifest { get; set; }
    }

    public class MatchSessionSummary
    {
        public string sessionId { get; set; } = "";
        public string path { get; set; } = "";
        public string createdUtc { get; set; } = "";
        public string roster { get; set; } = "";
        public bool hasHostLog { get; set; }
        public bool hasClientLog { get; set; }
    }
}
