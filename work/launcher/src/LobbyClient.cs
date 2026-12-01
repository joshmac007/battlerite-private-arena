using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace BattleriteArenaLauncher
{
    public class LobbyClient : IDisposable
    {
        readonly LauncherConfig _config;
        readonly MatchRunner _matchRunner;
        readonly object _writeLock = new object();
        readonly bool _suppressAutoLaunch;

        TcpClient _tcp;
        StreamWriter _writer;
        CancellationTokenSource _cts;
        LobbyState _currentState;

        public event Action<LobbyState> StateChanged;
        public event Action<string> Disconnected;
        public event Action<Dictionary<string, object>> LaunchReceived;

        public bool IsConnected { get { return _tcp != null && _tcp.Connected; } }
        public LobbyState CurrentState { get { return _currentState; } }

        public LobbyClient(LauncherConfig config, MatchRunner matchRunner, bool suppressAutoLaunch = false)
        {
            _config = config;
            _matchRunner = matchRunner;
            _suppressAutoLaunch = suppressAutoLaunch;
        }

        public static bool TryParseInvite(string input, out string hostIp, out int port)
        {
            hostIp = "";
            port = LauncherConstants.DefaultLobbyPort;
            if (string.IsNullOrWhiteSpace(input)) return false;
            var s = input.Trim();

            // Support bra://join/25.1.2.3:54374 or BRA@25.1.2.3:54374 or 25.1.2.3:54374 or 25.1.2.3
            var uriMatch = Regex.Match(s, @"^bra://join/([0-9.]+)(?::(\d+))?", RegexOptions.IgnoreCase);
            if (uriMatch.Success)
            {
                hostIp = uriMatch.Groups[1].Value;
                if (uriMatch.Groups[2].Success) int.TryParse(uriMatch.Groups[2].Value, out port);
                return true;
            }
            var braMatch = Regex.Match(s, @"^(?:BRA@)?([0-9.]+)(?::(\d+))?$", RegexOptions.IgnoreCase);
            if (braMatch.Success)
            {
                hostIp = braMatch.Groups[1].Value;
                if (braMatch.Groups[2].Success) int.TryParse(braMatch.Groups[2].Value, out port);
                return true;
            }
            return false;
        }

        public async Task<LobbyState> ConnectAsync(string hostIp, int lobbyPort, string password = "")
        {
            Disconnect();

            _tcp = new TcpClient { NoDelay = true };
            var connectTask = _tcp.ConnectAsync(hostIp, lobbyPort);
            var completed = await Task.WhenAny(connectTask, Task.Delay(5000));
            if (completed != connectTask || !_tcp.Connected)
            {
                Disconnect();
                throw new IOException("Could not reach lobby at " + hostIp + ":" + lobbyPort + ". Check Hamachi and the host's firewall.");
            }
            await connectTask;

            var stream = _tcp.GetStream();
            var reader = new StreamReader(stream, Encoding.UTF8);
            _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
            _cts = new CancellationTokenSource();

            var version = _config.InstalledManifest != null && !string.IsNullOrEmpty(_config.InstalledManifest.version)
                ? _config.InstalledManifest.version : LauncherConstants.LauncherVersion;

            Send(new Dictionary<string, object>
            {
                { "type", "JOIN" },
                { "playerName", _config.Settings.playerName },
                { "password", password ?? "" },
                { "version", version },
                { "simHash", _config.ComputeSimBuildHash() }
            });

            var firstLine = await reader.ReadLineAsync();
            if (string.IsNullOrWhiteSpace(firstLine))
            {
                Disconnect();
                throw new IOException("Host closed the connection during handshake.");
            }

            var firstMsg = JsonUtil.DeserializeDict(firstLine);
            var msgType = JsonUtil.GetString(firstMsg, "type");
            if (msgType == "ERROR")
            {
                Disconnect();
                throw new InvalidOperationException(JsonUtil.GetString(firstMsg, "message", "Could not join lobby."));
            }
            if (msgType != "WELCOME" || !firstMsg.ContainsKey("state"))
            {
                Disconnect();
                throw new IOException("Unexpected lobby handshake response.");
            }

            _currentState = JsonUtil.Deserialize<LobbyState>(JsonUtil.Serialize(firstMsg["state"]));
            if (_currentState != null && hostIp != "127.0.0.1")
            {
                _config.UpsertSquadPeer(new SquadPeer
                {
                    name = _currentState.hostName,
                    ip = hostIp,
                    port = lobbyPort
                });
            }

            EmitState(_currentState);
            var ignored = Task.Run(() => ReadLoop(reader, _cts.Token));
            return _currentState;
        }

        async Task ReadLoop(StreamReader reader, CancellationToken token)
        {
            string disconnectReason = "Disconnected from host.";
            try
            {
                while (!token.IsCancellationRequested && _tcp != null && _tcp.Connected)
                {
                    var line = await reader.ReadLineAsync();
                    if (line == null) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var msg = JsonUtil.DeserializeDict(line);
                    var type = JsonUtil.GetString(msg, "type");

                    if (type == "STATE" && msg.ContainsKey("state"))
                    {
                        _currentState = JsonUtil.Deserialize<LobbyState>(JsonUtil.Serialize(msg["state"]));
                        EmitState(_currentState);
                    }
                    else if (type == "LAUNCH")
                    {
                        var h = LaunchReceived;
                        if (h != null) h(msg);

                        if (!_suppressAutoLaunch && _matchRunner != null)
                        {
                            var hostIp = JsonUtil.GetString(msg, "hostIp");
                            var gamePort = JsonUtil.GetInt(msg, "gamePort", LauncherConstants.DefaultGamePort);
                            try { _matchRunner.LaunchClient(hostIp, gamePort); }
                            catch (Exception ex)
                            {
                                disconnectReason = "Failed to launch Battlerite client: " + ex.Message;
                            }
                        }
                    }
                    else if (type == "KICKED" || type == "CLOSED")
                    {
                        disconnectReason = JsonUtil.GetString(msg, "reason", "Lobby closed.");
                        break;
                    }
                }
            }
            catch { }
            finally
            {
                bool wasActive = _currentState != null;
                Disconnect();
                if (wasActive)
                {
                    var d = Disconnected;
                    if (d != null) d(disconnectReason);
                }
            }
        }

        public void PickChampion(string champion, List<string> rites)
        {
            Send(new Dictionary<string, object>
            {
                { "type", "PICK" },
                { "champion", champion },
                { "rites", rites ?? new List<string>() }
            });
        }

        public void SetReady(bool ready)
        {
            Send(new Dictionary<string, object>
            {
                { "type", "READY" },
                { "ready", ready }
            });
        }

        public void ClaimSeat(int seatIndex)
        {
            Send(new Dictionary<string, object>
            {
                { "type", "CLAIM_SEAT" },
                { "seatIndex", seatIndex }
            });
        }

        public void SendChat(string text)
        {
            Send(new Dictionary<string, object>
            {
                { "type", "CHAT" },
                { "text", text }
            });
        }

        public void Disconnect()
        {
            if (_cts != null) { try { _cts.Cancel(); } catch { } _cts = null; }
            if (_tcp != null) { try { _tcp.Close(); } catch { } _tcp = null; }
            _writer = null;
            if (_currentState != null)
            {
                _currentState = null;
                EmitState(null);
            }
        }

        void Send(object payload)
        {
            if (_writer == null) return;
            lock (_writeLock)
            {
                try { _writer.WriteLine(JsonUtil.Serialize(payload)); } catch { }
            }
        }

        void EmitState(LobbyState state)
        {
            var h = StateChanged;
            if (h != null) h(state);
        }

        public void Dispose()
        {
            Disconnect();
        }
    }
}
