using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace BattleriteArenaLauncher
{
    public static class NetworkDoctor
    {
        public static string ClassifyIp(string ip, string label = "")
        {
            if (string.IsNullOrWhiteSpace(ip)) return "LAN";
            if ((!string.IsNullOrEmpty(label) && label.IndexOf("Hamachi", StringComparison.OrdinalIgnoreCase) >= 0) ||
                ip.StartsWith("25.", StringComparison.Ordinal))
                return "Hamachi";
            if ((!string.IsNullOrEmpty(label) && label.IndexOf("Radmin", StringComparison.OrdinalIgnoreCase) >= 0) ||
                ip.StartsWith("26.", StringComparison.Ordinal))
                return "Radmin";
            if ((!string.IsNullOrEmpty(label) && label.IndexOf("Tailscale", StringComparison.OrdinalIgnoreCase) >= 0) ||
                Regex.IsMatch(ip, @"^100\.(6[4-9]|[7-9]\d|1[01]\d|12[0-7])\."))
                return "Tailscale";
            if (!string.IsNullOrEmpty(label) && label.IndexOf("ZeroTier", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ZeroTier";
            return "LAN";
        }

        public static List<NetworkAdapterInfo> GetActiveAdapters(string preferredIp = "")
        {
            var results = new List<NetworkAdapterInfo>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var ipProps = ni.GetIPProperties();
                    foreach (var ua in ipProps.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var ipStr = ua.Address.ToString();
                        if (ipStr.StartsWith("127.") || ipStr.StartsWith("169.254.")) continue;

                        var label = ni.Name + " - " + ni.Description;
                        var kind = ClassifyIp(ipStr, label);
                        bool isVpn = kind != "LAN";
                        var broadcast = ComputeBroadcastAddress(ua.Address, ua.IPv4Mask);

                        results.Add(new NetworkAdapterInfo
                        {
                            name = ni.Name,
                            description = ni.Description,
                            ip = ipStr,
                            broadcastIp = broadcast,
                            kind = kind,
                            isVpn = isVpn
                        });
                    }
                }
            }
            catch { }

            // Sort: preferred IP first, then Hamachi, then other VPNs, then LAN
            results = results
                .OrderByDescending(a => !string.IsNullOrWhiteSpace(preferredIp) && string.Equals(a.ip, preferredIp, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(a => a.kind == "Hamachi")
                .ThenByDescending(a => a.isVpn)
                .ThenBy(a => a.name)
                .ToList();

            if (results.Count > 0) results[0].recommended = true;
            return results;
        }

        public static string ComputeBroadcastAddress(IPAddress address, IPAddress mask)
        {
            try
            {
                if (address == null || mask == null) return "255.255.255.255";
                var ipBytes = address.GetAddressBytes();
                var maskBytes = mask.GetAddressBytes();
                if (ipBytes.Length != 4 || maskBytes.Length != 4) return "255.255.255.255";
                var bcast = new byte[4];
                for (int i = 0; i < 4; i++) bcast[i] = (byte)(ipBytes[i] | ~maskBytes[i]);
                return new IPAddress(bcast).ToString();
            }
            catch
            {
                return "255.255.255.255";
            }
        }

        public static NetworkDiagnostics RunDiagnostics(LauncherConfig config)
        {
            var adapters = GetActiveAdapters(config.Settings.preferredBindIp);
            var hamachi = adapters.FirstOrDefault(a => a.kind == "Hamachi");
            var primary = adapters.FirstOrDefault();

            return new NetworkDiagnostics
            {
                adapters = adapters,
                primaryAdapter = primary,
                hamachiConnected = hamachi != null,
                hamachiIp = hamachi != null ? hamachi.ip : "",
                firewallGameRule = HasFirewallRule(LauncherConstants.FirewallRuleGame) || HasFirewallRule("Battlerite Sim Arena host"),
                firewallLobbyUdpRule = HasFirewallRule(LauncherConstants.FirewallRuleLobbyUdp),
                firewallLobbyTcpRule = HasFirewallRule(LauncherConstants.FirewallRuleLobbyTcp),
                discoveredHamachiPeers = DiscoverLocalHamachiPeers(hamachi != null ? hamachi.ip : "")
            };
        }

        public static bool HasFirewallRule(string ruleName)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "netsh.exe",
                    Arguments = "advfirewall firewall show rule name=\"" + ruleName + "\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit(3000);
                    return p.ExitCode == 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool AddFirewallRulesElevated(LauncherConfig config, out string message)
        {
            var hostExe = Path.Combine(config.ServerSimDir, "MixedArenaHost.exe");
            var launcherExe = Process.GetCurrentProcess().MainModule.FileName;
            int gamePort = config.Settings.gamePort;
            int lobbyPort = config.Settings.lobbyPort;

            var cmds = new List<string>
            {
                string.Format("netsh advfirewall firewall delete rule name=\"{0}\" >nul 2>&1", LauncherConstants.FirewallRuleGame),
                string.Format("netsh advfirewall firewall add rule name=\"{0}\" dir=in action=allow program=\"{1}\" protocol=UDP localport={2} profile=any",
                    LauncherConstants.FirewallRuleGame, hostExe, gamePort),
                string.Format("netsh advfirewall firewall delete rule name=\"{0}\" >nul 2>&1", LauncherConstants.FirewallRuleLobbyUdp),
                string.Format("netsh advfirewall firewall add rule name=\"{0}\" dir=in action=allow program=\"{1}\" protocol=UDP localport={2} profile=any",
                    LauncherConstants.FirewallRuleLobbyUdp, launcherExe, lobbyPort),
                string.Format("netsh advfirewall firewall delete rule name=\"{0}\" >nul 2>&1", LauncherConstants.FirewallRuleLobbyTcp),
                string.Format("netsh advfirewall firewall add rule name=\"{0}\" dir=in action=allow program=\"{1}\" protocol=TCP localport={2} profile=any",
                    LauncherConstants.FirewallRuleLobbyTcp, launcherExe, lobbyPort)
            };

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c " + string.Join(" & ", cmds),
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit(15000);
                    if (p.ExitCode == 0)
                    {
                        message = "Windows Firewall rules added for Host UDP " + gamePort + " and Lobby/Browser " + lobbyPort + " (all profiles including Hamachi Public).";
                        return true;
                    }
                    message = "Firewall setup exited with code " + p.ExitCode + ".";
                    return false;
                }
            }
            catch (Exception ex)
            {
                message = "Firewall elevation cancelled or failed: " + ex.Message;
                return false;
            }
        }

        public static List<string> DiscoverLocalHamachiPeers(string localHamachiIp)
        {
            var peers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Try hamachi-2-cli list if installed
            var cliCandidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"LogMeIn Hamachi\x64\hamachi-2-cli.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"LogMeIn Hamachi\hamachi-2-cli.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"LogMeIn Hamachi\hamachi-2-cli.exe")
            };
            foreach (var cli in cliCandidates)
            {
                if (!File.Exists(cli)) continue;
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = cli,
                        Arguments = "list",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true
                    };
                    using (var p = Process.Start(psi))
                    {
                        var text = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(2000);
                        foreach (Match m in Regex.Matches(text, @"\b(25\.\d{1,3}\.\d{1,3}\.\d{1,3})\b"))
                        {
                            var ip = m.Groups[1].Value;
                            if (!string.Equals(ip, localHamachiIp, StringComparison.OrdinalIgnoreCase))
                                peers.Add(ip);
                        }
                    }
                    break;
                }
                catch { }
            }

            // 2. Fallback: scan Windows ARP table for 25.x.x.x entries (instant, zero dependency)
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "arp.exe",
                    Arguments = "-a",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    var text = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(2000);
                    foreach (Match m in Regex.Matches(text, @"\b(25\.\d{1,3}\.\d{1,3}\.\d{1,3})\b"))
                    {
                        var ip = m.Groups[1].Value;
                        if (!ip.EndsWith(".255") && !string.Equals(ip, localHamachiIp, StringComparison.OrdinalIgnoreCase))
                            peers.Add(ip);
                    }
                }
            }
            catch { }

            return peers.ToList();
        }

        public static Dictionary<string, object> TestPeerReachability(string ip, int lobbyPort)
        {
            var result = new Dictionary<string, object>
            {
                { "ip", ip },
                { "lobbyPort", lobbyPort },
                { "icmpOk", false },
                { "icmpMs", -1 },
                { "tcpOk", false },
                { "tcpMs", -1 },
                { "summary", "" }
            };

            try
            {
                using (var ping = new Ping())
                {
                    var reply = ping.Send(ip, 1500);
                    if (reply != null && reply.Status == IPStatus.Success)
                    {
                        result["icmpOk"] = true;
                        result["icmpMs"] = (int)reply.RoundtripTime;
                    }
                }
            }
            catch { }

            try
            {
                var sw = Stopwatch.StartNew();
                using (var tcp = new TcpClient())
                {
                    var ar = tcp.BeginConnect(ip, lobbyPort, null, null);
                    if (ar.AsyncWaitHandle.WaitOne(1500))
                    {
                        tcp.EndConnect(ar);
                        sw.Stop();
                        result["tcpOk"] = true;
                        result["tcpMs"] = (int)sw.ElapsedMilliseconds;
                    }
                }
            }
            catch { }

            bool icmpOk = (bool)result["icmpOk"];
            bool tcpOk = (bool)result["tcpOk"];
            if (tcpOk)
                result["summary"] = "Reachable! Lobby port " + lobbyPort + " responded in " + result["tcpMs"] + " ms.";
            else if (icmpOk)
                result["summary"] = "Host responds to ping (" + result["icmpMs"] + " ms), but Lobby port " + lobbyPort + " is not open (host hasn't opened a lobby or Windows Firewall is blocking it).";
            else
                result["summary"] = "No response from " + ip + ". Verify both PCs are connected in the same Hamachi network and the host firewall allows Private Arena.";

            return result;
        }
    }
}
