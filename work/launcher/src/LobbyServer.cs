using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BattleriteArenaLauncher
{
    public class LobbyServer : IDisposable
    {
        sealed class ClientConn
        {
            public string PlayerId;
            public string PlayerName;
            public string RemoteIp;
            public string ClientVersion;
            public TcpClient Tcp;
            public StreamWriter Writer;
            public readonly object WriteLock = new object();
        }

        readonly LauncherConfig _config;
        readonly MatchRunner _matchRunner;
        readonly object _lock = new object();
        readonly List<ClientConn> _clients = new List<ClientConn>();
        readonly List<ChampionInfo> _roster;

        TcpListener _listener;
        CancellationTokenSource _cts;
        LobbyState _state;
        string _password = "";
        string _hostPlayerId = "";
        string _bindIp = "";
        int _lobbyPort;
        int _gamePort;
        bool _suppressAutoLaunch; // used by automated tests

        public event Action<LobbyState> StateChanged;

        public bool IsHosting { get { lock (_lock) { return _state != null && _listener != null; } } }
        public int ListeningPort { get { return _lobbyPort; } }
        public LobbyState CurrentState { get { lock (_lock) { return CloneForPlayer(_hostPlayerId); } } }

        public LobbyServer(LauncherConfig config, MatchRunner matchRunner, List<ChampionInfo> roster, bool suppressAutoLaunch = false)
        {
            _config = config;
            _matchRunner = matchRunner;
            _roster = roster ?? new List<ChampionInfo>();
            _suppressAutoLaunch = suppressAutoLaunch;
            if (_matchRunner != null)
            {
                _matchRunner.MatchEnded += OnLocalMatchEnded;
                _matchRunner.StatusChanged += OnMatchStatusChanged;
            }
        }

        public LobbyState StartLobby(string lobbyName, int teamSize, string bindIp, int lobbyPort, int gamePort, bool blindPick, string password)
        {
            StopLobby();

            teamSize = Math.Max(1, Math.Min(3, teamSize));
            if (string.IsNullOrWhiteSpace(lobbyName)) lobbyName = _config.Settings.playerName + "'s Arena";
            if (string.IsNullOrWhiteSpace(bindIp))
            {
                var primary = NetworkDoctor.GetActiveAdapters(_config.Settings.preferredBindIp).FirstOrDefault();
                bindIp = primary != null ? primary.ip : "127.0.0.1";
            }

            _bindIp = bindIp;
            _lobbyPort = lobbyPort > 0 ? lobbyPort : LauncherConstants.DefaultLobbyPort;
            _gamePort = gamePort > 0 ? gamePort : LauncherConstants.DefaultGamePort;
            _password = password ?? "";
            _hostPlayerId = "host-" + Guid.NewGuid().ToString("N").Substring(0, 8);

            _listener = new TcpListener(IPAddress.Any, _lobbyPort);
            _listener.Start();
            _lobbyPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _cts = new CancellationTokenSource();

            var defaultChamp = _roster.FirstOrDefault(c => c.name == "Ashka") ?? _roster.FirstOrDefault();
            var seats = new List<LobbySeat>();
            int totalSeats = teamSize * 2;
            for (int i = 0; i < totalSeats; i++)
            {
                bool isHostSeat = i == 0;
                seats.Add(new LobbySeat
                {
                    seatIndex = i,
                    team = (i % 2) + 1,
                    occupiedBy = isHostSeat ? "human" : "empty",
                    playerId = isHostSeat ? _hostPlayerId : "",
                    playerName = isHostSeat ? _config.Settings.playerName : "",
                    playerIp = isHostSeat ? _bindIp : "",
                    isHost = isHostSeat,
                    champion = isHostSeat && defaultChamp != null ? defaultChamp.name : "",
                    rites = isHostSeat && defaultChamp != null ? new List<string>(defaultChamp.@default) : new List<string>(),
                    ready = false,
                    pingMs = isHostSeat ? 0 : -1,
                    clientVersion = isHostSeat ? LauncherConstants.LauncherVersion : ""
                });
            }

            lock (_lock)
            {
                _state = new LobbyState
                {
                    lobbyId = Guid.NewGuid().ToString("N").Substring(0, 12),
                    lobbyName = lobbyName.Trim(),
                    hostName = _config.Settings.playerName,
                    hostIp = _bindIp,
                    lobbyPort = _lobbyPort,
                    gamePort = _gamePort,
                    teamSize = teamSize,
                    blindPick = blindPick,
                    hasPassword = !string.IsNullOrEmpty(_password),
                    status = "lobby",
                    statusDetail = "Waiting for players to pick champions and ready up.",
                    version = _config.InstalledManifest != null && !string.IsNullOrEmpty(_config.InstalledManifest.version)
                        ? _config.InstalledManifest.version : LauncherConstants.LauncherVersion,
                    simHash = _config.ComputeSimBuildHash(),
                    inviteCode = LauncherConstants.InvitePrefix + _bindIp + ":" + _lobbyPort,
                    isHost = true,
                    selfPlayerId = _hostPlayerId,
                    seats = seats,
                    chat = new List<ChatMessage>()
                };
                AddSystemChatLocked("Lobby created (" + teamSize + "v" + teamSize + "). Invite: " + _state.inviteCode);
            }

            Task.Run(() => AcceptLoop(_cts.Token));
            BroadcastState();
            return CurrentState;
        }

        public LobbySummary GetBeaconSummary()
        {
            lock (_lock)
            {
                if (_state == null) return null;
                return new LobbySummary
                {
                    lobbyId = _state.lobbyId,
                    lobbyName = _state.lobbyName,
                    hostName = _state.hostName,
                    hostIp = _state.hostIp,
                    lobbyPort = _state.lobbyPort,
                    gamePort = _state.gamePort,
                    teamSize = _state.teamSize,
                    humanCount = _state.seats.Count(s => s.occupiedBy == "human"),
                    botCount = _state.seats.Count(s => s.occupiedBy == "bot"),
                    maxPlayers = _state.seats.Count,
                    inMatch = _state.status != "lobby",
                    hasPassword = _state.hasPassword,
                    blindPick = _state.blindPick,
                    version = _state.version,
                    simHash = _state.simHash,
                    protocolVersion = LauncherConstants.ProtocolVersion,
                    networkKind = NetworkDoctor.ClassifyIp(_state.hostIp),
                    pingMs = 0
                };
            }
        }

        public void StopLobby()
        {
            if (_cts != null) { try { _cts.Cancel(); } catch { } _cts = null; }
            if (_listener != null) { try { _listener.Stop(); } catch { } _listener = null; }
            lock (_lock)
            {
                foreach (var c in _clients)
                {
                    SendRaw(c, new Dictionary<string, object> { { "type", "CLOSED" }, { "reason", "Host closed the lobby." } });
                    try { c.Tcp.Close(); } catch { }
                }
                _clients.Clear();
                _state = null;
            }
            if (_matchRunner != null) _matchRunner.StopAll();
            NotifyHostUi();
        }

        async Task AcceptLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested && _listener != null)
            {
                try
                {
                    var tcp = await _listener.AcceptTcpClientAsync();
                    var ignored = Task.Run(() => HandleClientAsync(tcp, token));
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (token.IsCancellationRequested) break; }
                catch { if (token.IsCancellationRequested) break; }
            }
        }

        async Task HandleClientAsync(TcpClient tcp, CancellationToken token)
        {
            ClientConn conn = null;
            try
            {
                tcp.NoDelay = true;
                var remoteIp = ((IPEndPoint)tcp.Client.RemoteEndPoint).Address.ToString();
                var stream = tcp.GetStream();
                var reader = new StreamReader(stream, Encoding.UTF8);
                var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };

                var helloLine = await reader.ReadLineAsync();
                if (string.IsNullOrWhiteSpace(helloLine)) return;
                var hello = JsonUtil.DeserializeDict(helloLine);
                if (JsonUtil.GetString(hello, "type") != "JOIN")
                {
                    SendRaw(writer, new Dictionary<string, object> { { "type", "ERROR" }, { "message", "Expected JOIN handshake." } });
                    return;
                }

                var pwd = JsonUtil.GetString(hello, "password");
                var playerName = JsonUtil.GetString(hello, "playerName", "Guest").Trim();
                if (string.IsNullOrEmpty(playerName)) playerName = "Guest";
                if (playerName.Length > 24) playerName = playerName.Substring(0, 24);
                var clientVersion = JsonUtil.GetString(hello, "version", "");
                var clientSimHash = JsonUtil.GetString(hello, "simHash", "");

                lock (_lock)
                {
                    if (_state == null)
                    {
                        SendRaw(writer, new Dictionary<string, object> { { "type", "ERROR" }, { "message", "Lobby is closed." } });
                        return;
                    }
                    if (!string.IsNullOrEmpty(_password) && !string.Equals(pwd, _password, StringComparison.Ordinal))
                    {
                        SendRaw(writer, new Dictionary<string, object> { { "type", "ERROR" }, { "message", "Incorrect lobby password." } });
                        return;
                    }
                    if (_state.status != "lobby")
                    {
                        SendRaw(writer, new Dictionary<string, object> { { "type", "ERROR" }, { "message", "Match is already in progress." } });
                        return;
                    }

                    var openSeat = _state.seats.FirstOrDefault(s => s.occupiedBy == "empty");
                    if (openSeat == null)
                    {
                        SendRaw(writer, new Dictionary<string, object> { { "type", "ERROR" }, { "message", "Lobby is full." } });
                        return;
                    }

                    conn = new ClientConn
                    {
                        PlayerId = "p-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                        PlayerName = playerName,
                        RemoteIp = remoteIp,
                        ClientVersion = clientVersion,
                        Tcp = tcp,
                        Writer = writer
                    };

                    var defChamp = _roster.FirstOrDefault(c => c.name == "Jade") ?? _roster.FirstOrDefault();
                    openSeat.occupiedBy = "human";
                    openSeat.playerId = conn.PlayerId;
                    openSeat.playerName = conn.PlayerName;
                    openSeat.playerIp = remoteIp;
                    openSeat.isHost = false;
                    openSeat.champion = defChamp != null ? defChamp.name : "Jade";
                    openSeat.rites = defChamp != null ? new List<string>(defChamp.@default) : new List<string>();
                    openSeat.ready = false;
                    openSeat.clientVersion = clientVersion;

                    _clients.Add(conn);
                    AddSystemChatLocked(playerName + " joined Seat " + (openSeat.seatIndex + 1) + " (Team " + openSeat.team + ").");
                    if (!string.IsNullOrEmpty(_state.simHash) && !string.IsNullOrEmpty(clientSimHash) &&
                        !string.Equals(_state.simHash, clientSimHash, StringComparison.OrdinalIgnoreCase))
                    {
                        AddSystemChatLocked("Warning: " + playerName + " has a different sim build hash (" + clientSimHash + " vs " + _state.simHash + "). Recommend updating before match start.");
                    }
                }

                // Auto-remember this friend in the host's Squad Book
                if (remoteIp != "127.0.0.1")
                    _config.UpsertSquadPeer(new SquadPeer { name = playerName, ip = remoteIp, port = _lobbyPort });

                SendRaw(conn, new Dictionary<string, object>
                {
                    { "type", "WELCOME" },
                    { "playerId", conn.PlayerId },
                    { "state", CloneForPlayer(conn.PlayerId) }
                });
                BroadcastState();

                while (!token.IsCancellationRequested && tcp.Connected)
                {
                    var line = await reader.ReadLineAsync();
                    if (line == null) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var msg = JsonUtil.DeserializeDict(line);
                    HandlePlayerAction(conn.PlayerId, msg);
                }
            }
            catch { }
            finally
            {
                if (conn != null)
                {
                    bool changed = false;
                    lock (_lock)
                    {
                        _clients.Remove(conn);
                        if (_state != null)
                        {
                            var seat = _state.seats.FirstOrDefault(s => s.playerId == conn.PlayerId);
                            if (seat != null)
                            {
                                ClearSeat(seat);
                                AddSystemChatLocked(conn.PlayerName + " left the lobby.");
                                changed = true;
                            }
                        }
                    }
                    if (changed) BroadcastState();
                }
                try { tcp.Close(); } catch { }
            }
        }

        public void HostPickChampion(string champion, List<string> rites)
        {
            ApplyPick(_hostPlayerId, champion, rites);
        }

        public void HostToggleReady(bool ready)
        {
            ApplyReady(_hostPlayerId, ready);
        }

        public void HostClaimSeat(int seatIndex)
        {
            ApplyClaimSeat(_hostPlayerId, seatIndex);
        }

        public void HostSendChat(string text)
        {
            ApplyChat(_hostPlayerId, text);
        }

        public void HostSetBot(int seatIndex, bool addBot, string botChampion = null)
        {
            lock (_lock)
            {
                if (_state == null || _state.status != "lobby") return;
                var seat = _state.seats.FirstOrDefault(s => s.seatIndex == seatIndex);
                if (seat == null) return;
                if (addBot)
                {
                    if (seat.occupiedBy == "human") return;
                    var champ = _roster.FirstOrDefault(c => string.Equals(c.name, botChampion, StringComparison.OrdinalIgnoreCase))
                        ?? _roster.ElementAtOrDefault(seatIndex % Math.Max(1, _roster.Count));
                    seat.occupiedBy = "bot";
                    seat.playerId = "bot-" + seatIndex;
                    seat.playerName = "AI Bot";
                    seat.playerIp = "*";
                    seat.isHost = false;
                    seat.champion = champ != null ? champ.name : "Ashka";
                    seat.rites = champ != null ? new List<string>(champ.@default) : new List<string>();
                    seat.ready = true;
                    AddSystemChatLocked("AI Bot (" + seat.champion + ") added to Seat " + (seatIndex + 1) + ".");
                }
                else
                {
                    if (seat.occupiedBy != "bot") return;
                    ClearSeat(seat);
                    AddSystemChatLocked("AI Bot removed from Seat " + (seatIndex + 1) + ".");
                }
            }
            BroadcastState();
        }

        public void HostSetBotChampion(int seatIndex, string champion, List<string> rites)
        {
            lock (_lock)
            {
                if (_state == null || _state.status != "lobby") return;
                var seat = _state.seats.FirstOrDefault(s => s.seatIndex == seatIndex && s.occupiedBy == "bot");
                if (seat == null) return;
                seat.champion = champion;
                seat.rites = (rites ?? new List<string>()).Take(5).ToList();
            }
            BroadcastState();
        }

        public void HostSetBlindPick(bool blindPick)
        {
            lock (_lock)
            {
                if (_state == null || _state.status != "lobby") return;
                _state.blindPick = blindPick;
                AddSystemChatLocked("Pick mode changed to " + (blindPick ? "Blind Pick" : "Open Pick") + ".");
            }
            BroadcastState();
        }

        public void HostShuffleTeams()
        {
            lock (_lock)
            {
                if (_state == null || _state.status != "lobby") return;
                var occupied = _state.seats.Where(s => s.occupiedBy != "empty").ToList();
                var rng = new Random();
                var shuffled = occupied.OrderBy(_ => rng.Next()).ToList();
                // Keep Seat 0 as host if host is in Seat 0? No—let anyone shuffle freely, keeping host flag!
                var snapshots = shuffled.Select(CloneSeat).ToList();
                for (int i = 0; i < _state.seats.Count; i++)
                {
                    if (i < snapshots.Count)
                    {
                        var src = snapshots[i];
                        var dst = _state.seats[i];
                        dst.occupiedBy = src.occupiedBy;
                        dst.playerId = src.playerId;
                        dst.playerName = src.playerName;
                        dst.playerIp = src.playerIp;
                        dst.isHost = src.isHost;
                        dst.champion = src.champion;
                        dst.rites = new List<string>(src.rites);
                        dst.ready = src.occupiedBy == "bot";
                        dst.clientVersion = src.clientVersion;
                    }
                    else
                    {
                        ClearSeat(_state.seats[i]);
                    }
                }
                AddSystemChatLocked("Teams shuffled!");
            }
            BroadcastState();
        }

        public void HostKickPlayer(string playerId)
        {
            if (playerId == _hostPlayerId) return;
            ClientConn target = null;
            lock (_lock)
            {
                target = _clients.FirstOrDefault(c => c.PlayerId == playerId);
                if (target != null)
                {
                    _clients.Remove(target);
                    if (_state != null)
                    {
                        var seat = _state.seats.FirstOrDefault(s => s.playerId == playerId);
                        if (seat != null) ClearSeat(seat);
                        AddSystemChatLocked(target.PlayerName + " was kicked by the host.");
                    }
                }
            }
            if (target != null)
            {
                SendRaw(target, new Dictionary<string, object> { { "type", "KICKED" }, { "reason", "Removed from lobby by host." } });
                try { target.Tcp.Close(); } catch { }
                BroadcastState();
            }
        }

        public async Task<Dictionary<string, object>> HostStartMatchAsync()
        {
            List<LobbySeat> seatsCopy;
            string hostIp;
            int gamePort;
            List<ClientConn> guestsCopy;
            bool useSeatIps = true;

            lock (_lock)
            {
                if (_state == null) throw new InvalidOperationException("No active lobby.");
                if (_state.status != "lobby") throw new InvalidOperationException("Match is already starting or running.");
                if (_state.seats.Any(s => s.occupiedBy == "empty"))
                    throw new InvalidOperationException("Fill every seat with a player or an AI Bot before starting.");
                if (_state.seats.Any(s => string.IsNullOrWhiteSpace(s.champion)))
                    throw new InvalidOperationException("Every seat must have a champion selected.");

                // If two human players share the same IP (e.g., two local loopback test clients on 127.0.0.1),
                // use sequential launch so seats match reliably; across distinct Hamachi IPs, launch simultaneously with DATAHOST_SEAT_IPS!
                var humanIps = _state.seats.Where(s => s.occupiedBy == "human").Select(s => s.playerIp).ToList();
                bool duplicateIps = humanIps.Count != humanIps.Distinct(StringComparer.OrdinalIgnoreCase).Count();
                useSeatIps = !duplicateIps;

                _state.status = "starting";
                _state.statusDetail = "Starting Arena host...";
                seatsCopy = _state.seats.Select(CloneSeat).ToList();
                hostIp = _state.hostIp;
                gamePort = _state.gamePort;
                guestsCopy = new List<ClientConn>(_clients);
                AddSystemChatLocked("Match starting! All champions locked in.");
            }
            BroadcastState();

            var rosterStr = _matchRunner.BuildRosterString(seatsCopy);
            var launchInfo = new Dictionary<string, object>
            {
                { "hostIp", hostIp },
                { "gamePort", gamePort },
                { "roster", rosterStr },
                { "useSeatIps", useSeatIps }
            };

            if (_suppressAutoLaunch)
            {
                // Test mode: immediately push LAUNCH packets to connected lobby clients without spawning Battlerite.exe
                foreach (var guest in guestsCopy)
                {
                    var gSeat = seatsCopy.FirstOrDefault(s => s.playerId == guest.PlayerId);
                    SendRaw(guest, new Dictionary<string, object>
                    {
                        { "type", "LAUNCH" },
                        { "hostIp", hostIp },
                        { "gamePort", gamePort },
                        { "seatIndex", gSeat != null ? gSeat.seatIndex : -1 },
                        { "roster", rosterStr }
                    });
                }
                lock (_lock)
                {
                    if (_state != null)
                    {
                        _state.status = "in_match";
                        _state.statusDetail = "Match launched (test mode).";
                    }
                }
                BroadcastState();
                return launchInfo;
            }

            try
            {
                var cts = _cts != null ? _cts.Token : CancellationToken.None;
                var sessionDir = await _matchRunner.StartSimHostAsync(hostIp, gamePort, seatsCopy, useSeatIps, cts);

                lock (_lock)
                {
                    if (_state != null)
                    {
                        _state.status = "in_match";
                        _state.statusDetail = "Host ready! Launching clients...";
                    }
                }
                BroadcastState();

                if (useSeatIps)
                {
                    // All peers have unique IPs (Hamachi / LAN) -> launch host & every guest simultaneously!
                    _matchRunner.LaunchClient(hostIp, gamePort, sessionDir);
                    foreach (var guest in guestsCopy)
                    {
                        var gSeat = seatsCopy.FirstOrDefault(s => s.playerId == guest.PlayerId);
                        SendRaw(guest, new Dictionary<string, object>
                        {
                            { "type", "LAUNCH" },
                            { "hostIp", hostIp },
                            { "gamePort", gamePort },
                            { "seatIndex", gSeat != null ? gSeat.seatIndex : -1 },
                            { "roster", rosterStr }
                        });
                    }
                }
                else
                {
                    // Duplicate IPs (local multi-client) -> sequence launches by seat index
                    foreach (var seat in seatsCopy.OrderBy(s => s.seatIndex))
                    {
                        if (seat.occupiedBy != "human") continue;
                        if (seat.playerId == _hostPlayerId)
                        {
                            _matchRunner.LaunchClient(hostIp, gamePort, sessionDir);
                        }
                        else
                        {
                            var guest = guestsCopy.FirstOrDefault(c => c.PlayerId == seat.playerId);
                            if (guest != null)
                            {
                                SendRaw(guest, new Dictionary<string, object>
                                {
                                    { "type", "LAUNCH" },
                                    { "hostIp", hostIp },
                                    { "gamePort", gamePort },
                                    { "seatIndex", seat.seatIndex },
                                    { "roster", rosterStr }
                                });
                            }
                        }
                        await _matchRunner.WaitForSeatJoinedAsync(sessionDir, seat.seatIndex + 1, 20000, cts);
                    }
                }

                return launchInfo;
            }
            catch
            {
                lock (_lock)
                {
                    if (_state != null)
                    {
                        _state.status = "lobby";
                        _state.statusDetail = "Match failed to start.";
                    }
                }
                BroadcastState();
                throw;
            }
        }

        public void ReturnToLobby()
        {
            lock (_lock)
            {
                if (_state == null) return;
                _state.status = "lobby";
                _state.statusDetail = "Ready for rematch! Pick champions or click Ready.";
                foreach (var s in _state.seats)
                {
                    if (s.occupiedBy == "human") s.ready = false;
                }
                AddSystemChatLocked("Returned to lobby. Ready up for the next match!");
            }
            BroadcastState();
        }

        void OnLocalMatchEnded()
        {
            ReturnToLobby();
        }

        void OnMatchStatusChanged(string status, string detail)
        {
            lock (_lock)
            {
                if (_state == null) return;
                if (status == "starting" || status == "waiting_clients" || status == "in_match")
                    _state.statusDetail = detail;
            }
            BroadcastState();
        }

        void HandlePlayerAction(string playerId, Dictionary<string, object> msg)
        {
            var type = JsonUtil.GetString(msg, "type");
            if (type == "PICK")
            {
                ApplyPick(playerId, JsonUtil.GetString(msg, "champion"), JsonUtil.GetStringList(msg, "rites"));
            }
            else if (type == "READY")
            {
                ApplyReady(playerId, JsonUtil.GetBool(msg, "ready"));
            }
            else if (type == "CLAIM_SEAT")
            {
                ApplyClaimSeat(playerId, JsonUtil.GetInt(msg, "seatIndex", -1));
            }
            else if (type == "CHAT")
            {
                ApplyChat(playerId, JsonUtil.GetString(msg, "text"));
            }
        }

        void ApplyPick(string playerId, string champion, List<string> rites)
        {
            if (string.IsNullOrWhiteSpace(champion)) return;
            lock (_lock)
            {
                if (_state == null || _state.status != "lobby") return;
                var seat = _state.seats.FirstOrDefault(s => s.playerId == playerId);
                if (seat == null) return;
                seat.champion = champion.Trim();
                seat.rites = (rites ?? new List<string>()).Where(r => !string.IsNullOrWhiteSpace(r)).Distinct().Take(5).ToList();
                seat.ready = false;
            }
            BroadcastState();
        }

        void ApplyReady(string playerId, bool ready)
        {
            lock (_lock)
            {
                if (_state == null || _state.status != "lobby") return;
                var seat = _state.seats.FirstOrDefault(s => s.playerId == playerId);
                if (seat == null) return;
                if (ready && string.IsNullOrWhiteSpace(seat.champion)) return;
                seat.ready = ready;
            }
            BroadcastState();
        }

        void ApplyClaimSeat(string playerId, int targetSeatIndex)
        {
            lock (_lock)
            {
                if (_state == null || _state.status != "lobby") return;
                var current = _state.seats.FirstOrDefault(s => s.playerId == playerId);
                var target = _state.seats.FirstOrDefault(s => s.seatIndex == targetSeatIndex);
                if (current == null || target == null || current == target) return;
                if (target.occupiedBy != "empty") return;

                target.occupiedBy = current.occupiedBy;
                target.playerId = current.playerId;
                target.playerName = current.playerName;
                target.playerIp = current.playerIp;
                target.isHost = current.isHost;
                target.champion = current.champion;
                target.rites = new List<string>(current.rites);
                target.ready = false;
                target.pingMs = current.pingMs;
                target.clientVersion = current.clientVersion;

                ClearSeat(current);
                AddSystemChatLocked(target.playerName + " moved to Team " + target.team + " (Seat " + (target.seatIndex + 1) + ").");
            }
            BroadcastState();
        }

        void ApplyChat(string playerId, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();
            if (text.Length > 300) text = text.Substring(0, 300);

            lock (_lock)
            {
                if (_state == null) return;
                var seat = _state.seats.FirstOrDefault(s => s.playerId == playerId);
                var sender = seat != null ? seat.playerName : "Player";
                _state.chat.Add(new ChatMessage
                {
                    id = Guid.NewGuid().ToString("N").Substring(0, 8),
                    sender = sender,
                    text = text,
                    timestampUtc = DateTime.UtcNow.ToString("o"),
                    system = false
                });
                if (_state.chat.Count > 100) _state.chat.RemoveAt(0);
            }
            BroadcastState();
        }

        void AddSystemChatLocked(string text)
        {
            if (_state == null) return;
            _state.chat.Add(new ChatMessage
            {
                id = Guid.NewGuid().ToString("N").Substring(0, 8),
                sender = "System",
                text = text,
                timestampUtc = DateTime.UtcNow.ToString("o"),
                system = true
            });
            if (_state.chat.Count > 100) _state.chat.RemoveAt(0);
        }

        static void ClearSeat(LobbySeat seat)
        {
            seat.occupiedBy = "empty";
            seat.playerId = "";
            seat.playerName = "";
            seat.playerIp = "";
            seat.isHost = false;
            seat.champion = "";
            seat.rites = new List<string>();
            seat.ready = false;
            seat.pingMs = -1;
            seat.clientVersion = "";
        }

        static LobbySeat CloneSeat(LobbySeat s)
        {
            return new LobbySeat
            {
                seatIndex = s.seatIndex,
                team = s.team,
                occupiedBy = s.occupiedBy,
                playerId = s.playerId,
                playerName = s.playerName,
                playerIp = s.playerIp,
                isHost = s.isHost,
                champion = s.champion,
                rites = new List<string>(s.rites ?? new List<string>()),
                ready = s.ready,
                pingMs = s.pingMs,
                clientVersion = s.clientVersion
            };
        }

        LobbyState CloneForPlayer(string viewerPlayerId)
        {
            if (_state == null) return null;
            var viewerSeat = _state.seats.FirstOrDefault(s => s.playerId == viewerPlayerId);
            int viewerTeam = viewerSeat != null ? viewerSeat.team : 0;
            bool maskEnemies = _state.blindPick && _state.status == "lobby" && viewerTeam > 0;

            var seats = new List<LobbySeat>();
            foreach (var s in _state.seats)
            {
                var copy = CloneSeat(s);
                if (maskEnemies && s.occupiedBy == "human" && s.team != viewerTeam && s.playerId != viewerPlayerId)
                {
                    copy.champion = string.IsNullOrEmpty(s.champion) ? "" : "Hidden";
                    copy.rites = new List<string>();
                }
                seats.Add(copy);
            }

            return new LobbyState
            {
                lobbyId = _state.lobbyId,
                lobbyName = _state.lobbyName,
                hostName = _state.hostName,
                hostIp = _state.hostIp,
                lobbyPort = _state.lobbyPort,
                gamePort = _state.gamePort,
                teamSize = _state.teamSize,
                blindPick = _state.blindPick,
                hasPassword = _state.hasPassword,
                status = _state.status,
                statusDetail = _state.statusDetail,
                version = _state.version,
                simHash = _state.simHash,
                inviteCode = _state.inviteCode,
                isHost = viewerPlayerId == _hostPlayerId,
                selfPlayerId = viewerPlayerId,
                seats = seats,
                chat = new List<ChatMessage>(_state.chat)
            };
        }

        void BroadcastState()
        {
            List<ClientConn> clients;
            lock (_lock) { clients = new List<ClientConn>(_clients); }
            foreach (var c in clients)
            {
                LobbyState view;
                lock (_lock) { view = CloneForPlayer(c.PlayerId); }
                if (view != null)
                {
                    SendRaw(c, new Dictionary<string, object> { { "type", "STATE" }, { "state", view } });
                }
            }
            NotifyHostUi();
        }

        void NotifyHostUi()
        {
            LobbyState hostView;
            lock (_lock) { hostView = CloneForPlayer(_hostPlayerId); }
            var handler = StateChanged;
            if (handler != null) handler(hostView);
        }

        static void SendRaw(ClientConn conn, object payload)
        {
            if (conn == null || conn.Writer == null) return;
            lock (conn.WriteLock)
            {
                try { conn.Writer.WriteLine(JsonUtil.Serialize(payload)); } catch { }
            }
        }

        static void SendRaw(StreamWriter writer, object payload)
        {
            if (writer == null) return;
            try { writer.WriteLine(JsonUtil.Serialize(payload)); } catch { }
        }

        public void Dispose()
        {
            StopLobby();
        }
    }
}
