using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BattleriteArenaLauncher
{
    public class GameBrowserService : IDisposable
    {
        readonly LauncherConfig _config;
        readonly int _udpPort;
        readonly ConcurrentDictionary<string, LobbySummary> _lobbies = new ConcurrentDictionary<string, LobbySummary>(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string, long> _pendingPings = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        UdpClient _listener;
        CancellationTokenSource _cts;
        Func<LobbySummary> _hostedLobbyProvider;

        public event Action<List<LobbySummary>> LobbiesChanged;

        public GameBrowserService(LauncherConfig config, int? portOverride = null)
        {
            _config = config;
            _udpPort = portOverride ?? config.Settings.lobbyPort;
        }

        public int UdpPort { get { return _udpPort; } }

        public void SetHostedLobbyProvider(Func<LobbySummary> provider)
        {
            _hostedLobbyProvider = provider;
        }

        public void Start()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();

            try
            {
                _listener = new UdpClient();
                _listener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _listener.Client.Bind(new IPEndPoint(IPAddress.Any, _udpPort));
                _listener.EnableBroadcast = true;
            }
            catch
            {
                // Fallback to ephemeral port for listening/probing if another local instance already owns _udpPort
                _listener = new UdpClient(0);
                _listener.EnableBroadcast = true;
            }

            Task.Run(() => ReceiveLoop(_cts.Token));
            Task.Run(() => BeaconAndProbeLoop(_cts.Token));
        }

        public void Stop()
        {
            if (_cts == null) return;
            try { _cts.Cancel(); } catch { }
            try { if (_listener != null) _listener.Close(); } catch { }
            _listener = null;
            _cts = null;
        }

        public List<LobbySummary> GetLobbies()
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return _lobbies.Values
                .Where(l => now - l.lastSeenEpochMs <= 12000)
                .OrderBy(l => l.inMatch ? 1 : 0)
                .ThenBy(l => l.pingMs < 0 ? 9999 : l.pingMs)
                .ThenBy(l => l.lobbyName)
                .ToList();
        }

        public void ProbeNow(string ip = null, int? port = null)
        {
            if (!string.IsNullOrWhiteSpace(ip))
            {
                SendProbe(ip.Trim(), port ?? _udpPort);
                return;
            }
            ProbeAllTargets();
        }

        async Task ReceiveLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested && _listener != null)
            {
                try
                {
                    var res = await _listener.ReceiveAsync();
                    var text = Encoding.UTF8.GetString(res.Buffer);
                    HandlePacket(text, res.RemoteEndPoint);
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException)
                {
                    if (token.IsCancellationRequested) break;
                    await Task.Delay(250);
                }
                catch
                {
                    if (token.IsCancellationRequested) break;
                }
            }
        }

        void HandlePacket(string text, IPEndPoint remote)
        {
            var dict = JsonUtil.DeserializeDict(text);
            var type = JsonUtil.GetString(dict, "type");
            if (type == "BRA_BEACON" || type == "BRA_PONG")
            {
                var summary = JsonUtil.Deserialize<LobbySummary>(JsonUtil.Serialize(dict.ContainsKey("lobby") ? dict["lobby"] : dict));
                if (summary == null || string.IsNullOrWhiteSpace(summary.lobbyId)) return;

                if (string.IsNullOrWhiteSpace(summary.hostIp) || summary.hostIp == "0.0.0.0")
                    summary.hostIp = remote.Address.ToString();

                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                summary.lastSeenEpochMs = now;
                summary.source = type == "BRA_PONG" ? "direct" : "broadcast";

                var nonce = JsonUtil.GetString(dict, "nonce");
                long sentAt;
                if (!string.IsNullOrEmpty(nonce) && _pendingPings.TryRemove(nonce, out sentAt))
                {
                    summary.pingMs = Math.Max(1, (int)(now - sentAt));
                }
                else
                {
                    LobbySummary existing;
                    if (_lobbies.TryGetValue(summary.lobbyId, out existing) && existing.pingMs >= 0)
                        summary.pingMs = existing.pingMs;
                }

                _lobbies[summary.lobbyId] = summary;
                NotifyChanged();
            }
            else if (type == "BRA_PROBE")
            {
                var hosted = _hostedLobbyProvider != null ? _hostedLobbyProvider() : null;
                if (hosted == null) return;
                var nonce = JsonUtil.GetString(dict, "nonce");
                var reply = JsonUtil.Serialize(new Dictionary<string, object>
                {
                    { "type", "BRA_PONG" },
                    { "nonce", nonce },
                    { "lobby", hosted }
                });
                var bytes = Encoding.UTF8.GetBytes(reply);
                try { _listener.Send(bytes, bytes.Length, remote); } catch { }
            }
        }

        async Task BeaconAndProbeLoop(CancellationToken token)
        {
            int tick = 0;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    // 1. If hosting a lobby, broadcast beacon on Hamachi + active adapters
                    var hosted = _hostedLobbyProvider != null ? _hostedLobbyProvider() : null;
                    if (hosted != null)
                    {
                        BroadcastHostedBeacon(hosted);
                    }

                    // 2. Probe Squad Book peers + Hamachi neighbors + broadcast probe
                    if (tick % 2 == 0)
                    {
                        ProbeAllTargets();
                    }

                    // 3. Prune expired entries
                    PruneStale();
                    tick++;
                }
                catch { }

                try { await Task.Delay(1500, token); }
                catch (TaskCanceledException) { break; }
            }
        }

        void BroadcastHostedBeacon(LobbySummary hosted)
        {
            var payload = Encoding.UTF8.GetBytes(JsonUtil.Serialize(new Dictionary<string, object>
            {
                { "type", "BRA_BEACON" },
                { "lobby", hosted }
            }));

            var adapters = NetworkDoctor.GetActiveAdapters(_config.Settings.preferredBindIp);
            var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "255.255.255.255" };
            foreach (var a in adapters)
            {
                if (!string.IsNullOrWhiteSpace(a.broadcastIp)) targets.Add(a.broadcastIp);
                if (a.kind == "Hamachi") targets.Add("25.255.255.255");
            }

            // Send bound to each active interface so Windows doesn't drop Hamachi directed broadcasts on the Wi-Fi NIC
            foreach (var a in adapters)
            {
                try
                {
                    using (var sender = new UdpClient(new IPEndPoint(IPAddress.Parse(a.ip), 0)))
                    {
                        sender.EnableBroadcast = true;
                        foreach (var bcast in targets)
                        {
                            try { sender.Send(payload, payload.Length, bcast, _udpPort); } catch { }
                        }
                    }
                }
                catch { }
            }

            // Also send to every known Squad peer directly (unicast over Hamachi is 100% reliable)
            foreach (var peer in _config.Squad.ToList())
            {
                try
                {
                    if (_listener != null)
                        _listener.Send(payload, payload.Length, peer.ip, peer.port > 0 ? peer.port : _udpPort);
                }
                catch { }
            }
        }

        void ProbeAllTargets()
        {
            var probed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Saved Squad Book peers
            foreach (var peer in _config.Squad.ToList())
            {
                if (string.IsNullOrWhiteSpace(peer.ip)) continue;
                var port = peer.port > 0 ? peer.port : _udpPort;
                if (probed.Add(peer.ip + ":" + port))
                    SendProbe(peer.ip, port);
            }

            // 2. Auto-discovered Hamachi peers (hamachi-2-cli / ARP)
            var adapters = NetworkDoctor.GetActiveAdapters(_config.Settings.preferredBindIp);
            var hamachi = adapters.FirstOrDefault(a => a.kind == "Hamachi");
            foreach (var ip in NetworkDoctor.DiscoverLocalHamachiPeers(hamachi != null ? hamachi.ip : ""))
            {
                if (probed.Add(ip + ":" + _udpPort))
                    SendProbe(ip, _udpPort);
            }

            // 3. Re-ping any currently listed lobby to keep RTT fresh
            foreach (var lobby in _lobbies.Values.ToList())
            {
                if (probed.Add(lobby.hostIp + ":" + lobby.lobbyPort))
                    SendProbe(lobby.hostIp, lobby.lobbyPort);
            }

            // 4. Broadcast probe on Hamachi + LAN subnets
            foreach (var a in adapters)
            {
                var targets = new HashSet<string> { "255.255.255.255" };
                if (!string.IsNullOrWhiteSpace(a.broadcastIp)) targets.Add(a.broadcastIp);
                if (a.kind == "Hamachi") targets.Add("25.255.255.255");
                foreach (var t in targets)
                {
                    SendProbeFromInterface(a.ip, t, _udpPort);
                }
            }
        }

        public void SendProbe(string ip, int port)
        {
            if (_listener == null || string.IsNullOrWhiteSpace(ip)) return;
            var nonce = Guid.NewGuid().ToString("N").Substring(0, 12);
            _pendingPings[nonce] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var bytes = Encoding.UTF8.GetBytes(JsonUtil.Serialize(new Dictionary<string, object>
            {
                { "type", "BRA_PROBE" },
                { "nonce", nonce }
            }));
            try { _listener.Send(bytes, bytes.Length, ip, port); } catch { }
        }

        void SendProbeFromInterface(string localIp, string targetIp, int port)
        {
            if (_listener == null) return;
            var nonce = Guid.NewGuid().ToString("N").Substring(0, 12);
            _pendingPings[nonce] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var bytes = Encoding.UTF8.GetBytes(JsonUtil.Serialize(new Dictionary<string, object>
            {
                { "type", "BRA_PROBE" },
                { "nonce", nonce }
            }));
            try { _listener.Send(bytes, bytes.Length, targetIp, port); } catch { }
        }

        void PruneStale()
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            bool removed = false;
            foreach (var kv in _lobbies.ToList())
            {
                if (now - kv.Value.lastSeenEpochMs > 12000)
                {
                    LobbySummary ignored;
                    if (_lobbies.TryRemove(kv.Key, out ignored)) removed = true;
                }
            }
            // Trim old ping nonces
            foreach (var kv in _pendingPings.ToList())
            {
                if (now - kv.Value > 10000)
                {
                    long ignored;
                    _pendingPings.TryRemove(kv.Key, out ignored);
                }
            }
            if (removed) NotifyChanged();
        }

        void NotifyChanged()
        {
            var handler = LobbiesChanged;
            if (handler != null) handler(GetLobbies());
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
