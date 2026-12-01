using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BattleriteArenaLauncher
{
    public class MatchRunner : IDisposable
    {
        readonly LauncherConfig _config;
        Process _hostProcess;
        Process _clientProcess;
        string _currentSessionDir;
        readonly object _lock = new object();

        public event Action<string, string> StatusChanged; // state, detail
        public event Action MatchEnded;

        public bool IsRunning
        {
            get
            {
                lock (_lock)
                {
                    return (_hostProcess != null && !_hostProcess.HasExited) ||
                           (_clientProcess != null && !_clientProcess.HasExited);
                }
            }
        }

        public MatchRunner(LauncherConfig config)
        {
            _config = config;
        }

        public string BuildRosterString(List<LobbySeat> seats)
        {
            var ordered = seats.OrderBy(s => s.seatIndex).ToList();
            var parts = new List<string>();
            foreach (var s in ordered)
            {
                var champ = string.IsNullOrWhiteSpace(s.champion) ? "Ashka" : s.champion.Replace(" ", "");
                var entry = new List<string> { champ };
                if (s.rites != null)
                {
                    foreach (var r in s.rites.Where(x => !string.IsNullOrWhiteSpace(x)).Take(5))
                        entry.Add(r.Replace(" ", ""));
                }
                parts.Add(string.Join("+", entry));
            }
            return string.Join(",", parts);
        }

        public async Task<string> StartSimHostAsync(
            string bindIp,
            int gamePort,
            List<LobbySeat> seats,
            bool useSeatIps,
            CancellationToken token)
        {
            var hostExe = Path.Combine(_config.ServerSimDir, "MixedArenaHost.exe");
            if (!File.Exists(hostExe))
                throw new FileNotFoundException("Sim host not found at " + hostExe + ". Run Install / Repair first.");

            var steam = SteamLocator.FindBattleriteInstall(_config.Settings.steamInstallPath);
            if (string.IsNullOrEmpty(steam))
                throw new InvalidOperationException("Steam Battlerite install not found. Configure Steam path in Settings.");

            var sessionDir = CreateSessionDir("sim");
            var ordered = seats.OrderBy(s => s.seatIndex).ToList();
            var roster = BuildRosterString(ordered);
            File.WriteAllText(Path.Combine(sessionDir, "roster.txt"), roster, Encoding.ASCII);

            var botIndices = ordered.Where(s => s.occupiedBy == "bot").Select(s => s.seatIndex.ToString()).ToList();
            var seatIps = ordered.Select(s =>
            {
                if (s.occupiedBy == "bot") return "*";
                if (!useSeatIps || string.IsNullOrWhiteSpace(s.playerIp)) return "*";
                return s.playerIp;
            }).ToList();

            var logPath = Path.Combine(sessionDir, "host.log");
            var errPath = Path.Combine(sessionDir, "host.err");

            var args = string.Format("\"{0}\" \"{1}\" --local-opening {2} {3} {4} {5}",
                _config.ClientDir, steam, ordered.Count, bindIp, gamePort, roster);

            var psi = new ProcessStartInfo
            {
                FileName = hostExe,
                WorkingDirectory = _config.ServerSimDir,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.EnvironmentVariables["DATAHOST_MODE"] = "sim";
            if (botIndices.Count > 0)
                psi.EnvironmentVariables["DATAHOST_BOT_SEATS"] = string.Join(",", botIndices);
            if (useSeatIps)
                psi.EnvironmentVariables["DATAHOST_SEAT_IPS"] = string.Join(",", seatIps);

            EmitStatus("starting", "Starting Arena simulation host (loading retail data ~15-20s)...");

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var readyTcs = new TaskCompletionSource<bool>();
            var logWriter = new StreamWriter(logPath, false, Encoding.UTF8) { AutoFlush = true };
            var errWriter = new StreamWriter(errPath, false, Encoding.UTF8) { AutoFlush = true };
            var errBuffer = new StringBuilder();

            proc.OutputDataReceived += (s, e) =>
            {
                if (e.Data == null) return;
                try { logWriter.WriteLine(e.Data); } catch { }
                if (e.Data.IndexOf("Waiting for", StringComparison.OrdinalIgnoreCase) >= 0)
                    readyTcs.TrySetResult(true);
            };
            proc.ErrorDataReceived += (s, e) =>
            {
                if (e.Data == null) return;
                try { errWriter.WriteLine(e.Data); } catch { }
                lock (errBuffer) { if (errBuffer.Length < 4000) errBuffer.AppendLine(e.Data); }
            };
            proc.Exited += (s, e) =>
            {
                readyTcs.TrySetResult(false);
                try { logWriter.Dispose(); } catch { }
                try { errWriter.Dispose(); } catch { }
            };

            lock (_lock)
            {
                StopInternal();
                _currentSessionDir = sessionDir;
                _hostProcess = proc;
            }

            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            var timeoutTask = Task.Delay(TimeSpan.FromSeconds(180), token);
            var completed = await Task.WhenAny(readyTcs.Task, timeoutTask);
            if (completed != readyTcs.Task || !readyTcs.Task.Result)
            {
                string errText;
                lock (errBuffer) { errText = errBuffer.ToString().Trim(); }
                StopAll();
                if (token.IsCancellationRequested)
                    throw new OperationCanceledException("Match start cancelled.");
                throw new InvalidOperationException("Arena host failed to start: " + (string.IsNullOrEmpty(errText) ? "See " + logPath : errText));
            }

            EmitStatus("waiting_clients", "Arena host ready on UDP " + bindIp + ":" + gamePort + ". Launching clients...");
            return sessionDir;
        }

        public async Task<bool> WaitForSeatJoinedAsync(string sessionDir, int seatNumber1Based, int timeoutMs, CancellationToken token)
        {
            var logPath = Path.Combine(sessionDir, "host.log");
            var pattern = "Seat " + seatNumber1Based + "/";
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline && !token.IsCancellationRequested)
            {
                lock (_lock)
                {
                    if (_hostProcess == null || _hostProcess.HasExited) return false;
                }
                try
                {
                    if (File.Exists(logPath))
                    {
                        using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var sr = new StreamReader(fs))
                        {
                            var content = sr.ReadToEnd();
                            if (content.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
                                return true;
                        }
                    }
                }
                catch { }
                await Task.Delay(150, token);
            }
            return false;
        }

        public void LaunchClient(string hostIp, int gamePort, string sessionDir = null)
        {
            var gameExe = Path.Combine(_config.ClientDir, "Battlerite.exe");
            if (!File.Exists(gameExe))
                throw new FileNotFoundException("Private Battlerite client not found at " + gameExe);

            if (string.IsNullOrEmpty(sessionDir))
                sessionDir = CreateSessionDir("join");

            var clientLog = Path.Combine(sessionDir, "client.log");
            var dataPath = Path.Combine(_config.ClientDir, "Battlerite");

            var argsList = new List<string>
            {
                "-autoConn",
                "-gameIp", hostIp,
                "-gamePort", gamePort.ToString(),
                "-vesperTrainingProfile",
                "-gamedatapath", "\"" + dataPath + "\"",
                "-logFile", "\"" + clientLog + "\""
            };

            if (_config.Settings.windowed)
            {
                argsList.Add("-screen-fullscreen"); argsList.Add("0");
                argsList.Add("-screen-width"); argsList.Add(Math.Max(640, _config.Settings.screenWidth).ToString());
                argsList.Add("-screen-height"); argsList.Add(Math.Max(360, _config.Settings.screenHeight).ToString());
            }

            var psi = new ProcessStartInfo
            {
                FileName = gameExe,
                WorkingDirectory = _config.ClientDir,
                Arguments = string.Join(" ", argsList),
                UseShellExecute = false
            };

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.Exited += (s, e) =>
            {
                if (_config.Settings.autoArchiveReplays)
                {
                    try { ArchiveNewReplays(); } catch { }
                }
                lock (_lock)
                {
                    if (_hostProcess != null && !_hostProcess.HasExited)
                    {
                        try { _hostProcess.Kill(); } catch { }
                    }
                }
                EmitStatus("lobby", "Match ended. Returned to lobby.");
                var ended = MatchEnded;
                if (ended != null) ended();
            };

            lock (_lock)
            {
                _currentSessionDir = sessionDir;
                _clientProcess = proc;
            }

            EmitStatus("in_match", "Connected to " + hostIp + ":" + gamePort);
            proc.Start();
        }

        public async Task StartSoloPracticeAsync(int teamSize, string playerChampion, List<string> playerRites, List<string> botChampions, CancellationToken token)
        {
            var totalSeats = Math.Max(1, Math.Min(3, teamSize)) * 2;
            var defaultBots = new[] { "Ashka", "Jade", "Croak", "Pearl", "Raigon", "Lucie" };
            var seats = new List<LobbySeat>();
            for (int i = 0; i < totalSeats; i++)
            {
                bool isHuman = i == 0;
                string botChamp = (botChampions != null && i - 1 >= 0 && i - 1 < botChampions.Count && !string.IsNullOrWhiteSpace(botChampions[i - 1]))
                    ? botChampions[i - 1]
                    : defaultBots[i % defaultBots.Length];
                seats.Add(new LobbySeat
                {
                    seatIndex = i,
                    team = (i % 2) + 1,
                    occupiedBy = isHuman ? "human" : "bot",
                    playerName = isHuman ? _config.Settings.playerName : "AI Bot " + i,
                    playerIp = isHuman ? "127.0.0.1" : "*",
                    champion = isHuman ? playerChampion : botChamp,
                    rites = isHuman ? (playerRites ?? new List<string>()) : new List<string>()
                });
            }

            var sessionDir = await StartSimHostAsync("127.0.0.1", _config.Settings.gamePort, seats, true, token);
            LaunchClient("127.0.0.1", _config.Settings.gamePort, sessionDir);
        }

        public void StopAll()
        {
            lock (_lock) { StopInternal(); }
        }

        void StopInternal()
        {
            try { if (_hostProcess != null && !_hostProcess.HasExited) _hostProcess.Kill(); } catch { }
            try { if (_hostProcess != null) _hostProcess.Dispose(); } catch { }
            _hostProcess = null;

            try { if (_clientProcess != null && !_clientProcess.HasExited) _clientProcess.Kill(); } catch { }
            try { if (_clientProcess != null) _clientProcess.Dispose(); } catch { }
            _clientProcess = null;
        }

        string CreateSessionDir(string prefix)
        {
            var dir = Path.Combine(_config.SessionsDir, prefix + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public int ArchiveNewReplays()
        {
            Directory.CreateDirectory(_config.ReplaysArchiveDir);
            int copied = 0;
            var sources = new List<string>
            {
                Path.Combine(_config.ClientDir, @"Battlerite\ClientReplays")
            };
            var steam = SteamLocator.FindBattleriteInstall(_config.Settings.steamInstallPath);
            if (!string.IsNullOrEmpty(steam))
                sources.Add(Path.Combine(steam, @"Battlerite\ClientReplays"));

            foreach (var srcDir in sources.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(srcDir)) continue;
                foreach (var file in Directory.GetFiles(srcDir, "*.clientreplay"))
                {
                    var name = Path.GetFileName(file);
                    var dest = Path.Combine(_config.ReplaysArchiveDir, name);
                    if (File.Exists(dest)) continue;
                    try
                    {
                        File.Copy(file, dest, false);
                        copied++;
                    }
                    catch { }
                }
            }
            return copied;
        }

        public List<MatchSessionSummary> GetRecentSessions(int max = 15)
        {
            var list = new List<MatchSessionSummary>();
            if (!Directory.Exists(_config.SessionsDir)) return list;
            foreach (var dir in Directory.GetDirectories(_config.SessionsDir)
                .OrderByDescending(d => Directory.GetCreationTimeUtc(d))
                .Take(max))
            {
                var rosterPath = Path.Combine(dir, "roster.txt");
                list.Add(new MatchSessionSummary
                {
                    sessionId = Path.GetFileName(dir),
                    path = dir,
                    createdUtc = Directory.GetCreationTimeUtc(dir).ToString("o"),
                    roster = File.Exists(rosterPath) ? File.ReadAllText(rosterPath).Trim() : "",
                    hasHostLog = File.Exists(Path.Combine(dir, "host.log")),
                    hasClientLog = File.Exists(Path.Combine(dir, "client.log"))
                });
            }
            return list;
        }

        public string ExportBugReportZip(string sessionId = null)
        {
            var reportsDir = Path.Combine(_config.PrivateDir, "bug-reports");
            Directory.CreateDirectory(reportsDir);

            string sessionDir = null;
            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                var candidate = Path.Combine(_config.SessionsDir, Path.GetFileName(sessionId));
                if (Directory.Exists(candidate)) sessionDir = candidate;
            }
            if (sessionDir == null && Directory.Exists(_config.SessionsDir))
            {
                sessionDir = Directory.GetDirectories(_config.SessionsDir)
                    .OrderByDescending(d => Directory.GetCreationTimeUtc(d))
                    .FirstOrDefault();
            }

            var outZip = Path.Combine(reportsDir, "bug-report-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".zip");
            if (File.Exists(outZip)) File.Delete(outZip);

            using (var zip = ZipFile.Open(outZip, ZipArchiveMode.Create))
            {
                // Add diagnostics snapshot
                var diagJson = JsonUtil.Serialize(new Dictionary<string, object>
                {
                    { "exportedUtc", DateTime.UtcNow.ToString("o") },
                    { "launcherVersion", LauncherConstants.LauncherVersion },
                    { "install", SteamLocator.GetInstallStatus(_config) },
                    { "network", NetworkDoctor.RunDiagnostics(_config) }
                });
                var diagEntry = zip.CreateEntry("diagnostics.json");
                using (var sw = new StreamWriter(diagEntry.Open(), Encoding.UTF8)) sw.Write(diagJson);

                if (!string.IsNullOrEmpty(sessionDir) && Directory.Exists(sessionDir))
                {
                    foreach (var f in Directory.GetFiles(sessionDir))
                    {
                        try { zip.CreateEntryFromFile(f, "session/" + Path.GetFileName(f), CompressionLevel.Optimal); }
                        catch { }
                    }
                }

                // Attach the single newest archived replay if one exists
                if (Directory.Exists(_config.ReplaysArchiveDir))
                {
                    var latestReplay = Directory.GetFiles(_config.ReplaysArchiveDir, "*.clientreplay")
                        .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                        .FirstOrDefault();
                    if (!string.IsNullOrEmpty(latestReplay))
                    {
                        try { zip.CreateEntryFromFile(latestReplay, "replay/" + Path.GetFileName(latestReplay), CompressionLevel.Optimal); }
                        catch { }
                    }
                }
            }

            return outZip;
        }

        void EmitStatus(string state, string detail)
        {
            var h = StatusChanged;
            if (h != null) h(state, detail);
        }

        public void Dispose()
        {
            StopAll();
        }
    }
}
