export interface LauncherSettings {
  playerName: string;
  updateChannel: 'stable' | 'experimental';
  autoCheckUpdates: boolean;
  autoArchiveReplays: boolean;
  soundAlerts: boolean;
  windowed: boolean;
  screenWidth: number;
  screenHeight: number;
  preferredBindIp: string;
  gamePort: number;
  lobbyPort: number;
  steamInstallPath: string;
  githubApiBase: string;
  githubToken: string;
}

export interface SquadPeer {
  name: string;
  ip: string;
  port: number;
  network: string;
  lastSeenUtc: string;
}

export interface SavedLoadout {
  id: string;
  champion: string;
  name: string;
  rites: string[];
}

export interface AbilityInfo {
  slot: string;
  name: string;
  description: string;
}

export interface BattleriteInfo {
  name: string;
  type: string;
  slot: string;
  description: string;
  category: string;
}

export interface ChampionInfo {
  name: string;
  id: number;
  folder: string;
  role: 'Melee' | 'Ranged' | 'Support' | string;
  title: string;
  description: string;
  custom: boolean;
  status: string;
  portraitDataUrl: string;
  default: string[];
  battlerites: BattleriteInfo[];
  abilities: AbilityInfo[];
}

export interface NetworkAdapterInfo {
  name: string;
  description: string;
  ip: string;
  broadcastIp: string;
  kind: string;
  isVpn: boolean;
  recommended: boolean;
}

export interface NetworkDiagnostics {
  adapters: NetworkAdapterInfo[];
  primaryAdapter: NetworkAdapterInfo | null;
  hamachiConnected: boolean;
  hamachiIp: string;
  firewallGameRule: boolean;
  firewallLobbyUdpRule: boolean;
  firewallLobbyTcpRule: boolean;
  discoveredHamachiPeers: string[];
}

export interface InstallStatus {
  installRoot: string;
  clientInstalled: boolean;
  simHostInstalled: boolean;
  steamPath: string;
  steamBuild: string;
  steamBuildMatches: boolean;
  installedVersion: string;
  simBuildHash: string;
  archivedReplayCount: number;
}

export interface LobbySummary {
  lobbyId: string;
  lobbyName: string;
  hostName: string;
  hostIp: string;
  lobbyPort: number;
  gamePort: number;
  teamSize: number;
  humanCount: number;
  botCount: number;
  maxPlayers: number;
  inMatch: boolean;
  hasPassword: boolean;
  blindPick: boolean;
  version: string;
  simHash: string;
  protocolVersion: number;
  networkKind: string;
  source: string;
  pingMs: number;
  lastSeenEpochMs: number;
}

export interface LobbySeat {
  seatIndex: number;
  team: number;
  occupiedBy: 'human' | 'bot' | 'empty';
  playerId: string;
  playerName: string;
  playerIp: string;
  isHost: boolean;
  champion: string;
  rites: string[];
  ready: boolean;
  pingMs: number;
  clientVersion: string;
}

export interface ChatMessage {
  id: string;
  sender: string;
  text: string;
  timestampUtc: string;
  system: boolean;
}

export interface LobbyState {
  lobbyId: string;
  lobbyName: string;
  hostName: string;
  hostIp: string;
  lobbyPort: number;
  gamePort: number;
  teamSize: number;
  blindPick: boolean;
  hasPassword: boolean;
  status: 'lobby' | 'starting' | 'in_match';
  statusDetail: string;
  version: string;
  simHash: string;
  inviteCode: string;
  isHost: boolean;
  selfPlayerId: string;
  seats: LobbySeat[];
  chat: ChatMessage[];
}

export interface UpdateCheckResult {
  updateAvailable: boolean;
  currentVersion: string;
  latestVersion: string;
  channel: string;
  releaseNotes: string;
  htmlUrl: string;
  error: string;
  manifest?: {
    version: string;
    tag: string;
    publishedAt: string;
    requiredSteamBuild: string;
    simHash: string;
    payloads: Array<{ name: string; size: number; target: string }>;
  };
}

export interface MatchSessionSummary {
  sessionId: string;
  path: string;
  createdUtc: string;
  roster: string;
  hasHostLog: boolean;
  hasClientLog: boolean;
}

export interface BootstrapData {
  appName: string;
  version: string;
  githubUrl: string;
  settings: LauncherSettings;
  install: InstallStatus;
  network: NetworkDiagnostics;
  roster: ChampionInfo[];
  loadouts: SavedLoadout[];
  squad: SquadPeer[];
  lobbies: LobbySummary[];
  lobbyState: LobbyState | null;
  sessions: MatchSessionSummary[];
}
