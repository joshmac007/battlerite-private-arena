using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace BattleriteArenaLauncher
{
    public class GitHubUpdater
    {
        readonly LauncherConfig _config;
        public event Action<string, int> ProgressChanged; // message, percent (0-100)

        public GitHubUpdater(LauncherConfig config)
        {
            _config = config;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch { }
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(string channelOverride = null)
        {
            var channel = string.IsNullOrWhiteSpace(channelOverride)
                ? (_config.Settings.updateChannel ?? "stable")
                : channelOverride;
            var currentVersion = _config.InstalledManifest != null && !string.IsNullOrEmpty(_config.InstalledManifest.version)
                ? _config.InstalledManifest.version
                : LauncherConstants.LauncherVersion;

            var result = new UpdateCheckResult
            {
                currentVersion = currentVersion,
                latestVersion = currentVersion,
                channel = channel
            };

            try
            {
                var apiBase = (_config.Settings.githubApiBase ?? "https://api.github.com").TrimEnd('/');
                var url = string.Format("{0}/repos/{1}/{2}/releases?per_page=15",
                    apiBase, LauncherConstants.GitHubOwner, LauncherConstants.GitHubRepo);

                var json = await DownloadStringAsync(url);
                var releases = JsonUtil.Deserialize<List<Dictionary<string, object>>>(json) ?? new List<Dictionary<string, object>>();

                Dictionary<string, object> chosen = null;
                foreach (var rel in releases)
                {
                    if (JsonUtil.GetBool(rel, "draft")) continue;
                    bool pre = JsonUtil.GetBool(rel, "prerelease");
                    if (string.Equals(channel, "stable", StringComparison.OrdinalIgnoreCase) && pre) continue;
                    chosen = rel;
                    break;
                }

                if (chosen == null)
                {
                    result.error = "No published " + channel + " releases found yet on GitHub.";
                    return result;
                }

                var tag = JsonUtil.GetString(chosen, "tag_name");
                var body = JsonUtil.GetString(chosen, "body");
                var htmlUrl = JsonUtil.GetString(chosen, "html_url");
                var publishedAt = JsonUtil.GetString(chosen, "published_at");
                var assetsObj = chosen.ContainsKey("assets") ? chosen["assets"] as System.Collections.IEnumerable : null;
                var assets = new List<Dictionary<string, object>>();
                if (assetsObj != null)
                {
                    foreach (var a in assetsObj)
                    {
                        var ad = a as Dictionary<string, object>;
                        if (ad != null) assets.Add(ad);
                    }
                }

                var manifestAsset = assets.FirstOrDefault(a =>
                    string.Equals(JsonUtil.GetString(a, "name"), "manifest.json", StringComparison.OrdinalIgnoreCase));

                ReleaseManifest manifest;
                if (manifestAsset != null)
                {
                    var mUrl = JsonUtil.GetString(manifestAsset, "browser_download_url");
                    var mJson = await DownloadStringAsync(mUrl);
                    manifest = JsonUtil.Deserialize<ReleaseManifest>(mJson) ?? new ReleaseManifest();
                    if (string.IsNullOrEmpty(manifest.tag)) manifest.tag = tag;
                    if (string.IsNullOrEmpty(manifest.version)) manifest.version = NormalizeVersion(tag);
                    if (string.IsNullOrEmpty(manifest.releaseNotes)) manifest.releaseNotes = body;
                    if (string.IsNullOrEmpty(manifest.htmlUrl)) manifest.htmlUrl = htmlUrl;
                    if (string.IsNullOrEmpty(manifest.publishedAt)) manifest.publishedAt = publishedAt;
                }
                else
                {
                    manifest = new ReleaseManifest
                    {
                        version = NormalizeVersion(tag),
                        tag = tag,
                        channel = JsonUtil.GetBool(chosen, "prerelease") ? "experimental" : "stable",
                        publishedAt = publishedAt,
                        releaseNotes = body,
                        htmlUrl = htmlUrl,
                        payloads = new List<ReleasePayloadItem>()
                    };
                }

                // Ensure payload URLs resolve against release assets if relative or missing
                foreach (var p in manifest.payloads)
                {
                    if (string.IsNullOrWhiteSpace(p.url))
                    {
                        var match = assets.FirstOrDefault(a =>
                            string.Equals(JsonUtil.GetString(a, "name"), p.name, StringComparison.OrdinalIgnoreCase));
                        if (match != null) p.url = JsonUtil.GetString(match, "browser_download_url");
                    }
                }

                result.manifest = manifest;
                result.latestVersion = manifest.version;
                result.releaseNotes = manifest.releaseNotes;
                result.htmlUrl = manifest.htmlUrl;

                var localSimHash = _config.ComputeSimBuildHash();
                bool newerVersion = CompareVersions(manifest.version, currentVersion) > 0;
                bool hashChanged = !string.IsNullOrEmpty(manifest.simHash) &&
                                   !string.IsNullOrEmpty(localSimHash) &&
                                   !string.Equals(manifest.simHash, localSimHash, StringComparison.OrdinalIgnoreCase);
                result.updateAvailable = newerVersion || hashChanged;
                return result;
            }
            catch (WebException wex)
            {
                var resp = wex.Response as HttpWebResponse;
                if (resp != null && (int)resp.StatusCode == 404)
                    result.error = "GitHub repository or releases not accessible (404). Ensure joshmac007/battlerite-private-arena is public and has a published release.";
                else
                    result.error = "Update check failed: " + wex.Message;
                return result;
            }
            catch (Exception ex)
            {
                result.error = "Update check failed: " + ex.Message;
                return result;
            }
        }

        public async Task<Dictionary<string, object>> ApplyUpdateAsync(ReleaseManifest manifest, bool allowSelfRestart = true)
        {
            if (manifest == null) throw new ArgumentNullException("manifest");

            var stageRoot = Path.Combine(_config.PrivateDir, "update-stage-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(stageRoot);

            var installedHashes = _config.InstalledManifest != null && _config.InstalledManifest.fileHashes != null
                ? _config.InstalledManifest.fileHashes
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            int downloadedCount = 0;
            int skippedCount = 0;
            bool needsRestart = false;
            string launcherStageDir = null;

            try
            {
                int total = Math.Max(1, manifest.payloads.Count);
                int idx = 0;

                foreach (var payload in manifest.payloads)
                {
                    idx++;
                    int pctBase = (int)((idx - 1) * 80.0 / total);

                    string prevHash;
                    bool alreadyHave = !string.IsNullOrEmpty(payload.sha256) &&
                                       installedHashes.TryGetValue(payload.name, out prevHash) &&
                                       string.Equals(prevHash, payload.sha256, StringComparison.OrdinalIgnoreCase) &&
                                       VerifyTargetExists(payload.target);
                    if (alreadyHave)
                    {
                        skippedCount++;
                        EmitProgress("Up to date: " + payload.name, pctBase + 10);
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(payload.url))
                        throw new InvalidOperationException("Missing download URL for payload: " + payload.name);

                    EmitProgress("Downloading " + payload.name + "...", pctBase + 5);
                    var localFile = Path.Combine(stageRoot, Path.GetFileName(payload.name));
                    await DownloadFileAsync(payload.url, localFile);

                    if (!string.IsNullOrWhiteSpace(payload.sha256))
                    {
                        EmitProgress("Verifying SHA-256 for " + payload.name + "...", pctBase + 15);
                        var actual = JsonUtil.Sha256File(localFile);
                        if (!string.Equals(actual, payload.sha256, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("SHA-256 mismatch for " + payload.name + " (expected " + payload.sha256 + ", got " + actual + ").");
                    }

                    downloadedCount++;
                    EmitProgress("Applying " + payload.name + "...", pctBase + 20);

                    if (payload.target == "kit-sim")
                    {
                        ApplyKitSimZip(localFile);
                    }
                    else if (payload.target == "kit-client")
                    {
                        ApplyKitClientZip(localFile);
                    }
                    else if (payload.target == "roster")
                    {
                        var dest = Path.Combine(_config.InstallRoot, "champion-roster.json");
                        File.Copy(localFile, dest, true);
                    }
                    else if (payload.target == "launcher")
                    {
                        launcherStageDir = Path.Combine(_config.PrivateDir, "launcher-update-staged");
                        if (Directory.Exists(launcherStageDir)) Directory.Delete(launcherStageDir, true);
                        ZipFile.ExtractToDirectory(localFile, launcherStageDir);
                        needsRestart = true;
                    }
                }

                // Update stored hashes & manifest
                if (manifest.fileHashes == null)
                    manifest.fileHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in manifest.payloads)
                {
                    if (!string.IsNullOrEmpty(p.sha256))
                        manifest.fileHashes[p.name] = p.sha256;
                }
                _config.SaveInstalledManifest(manifest);

                EmitProgress("Update v" + manifest.version + " installed!", 100);

                if (needsRestart && allowSelfRestart && !string.IsNullOrEmpty(launcherStageDir))
                {
                    SpawnLauncherSwapper(launcherStageDir);
                }

                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "version", manifest.version },
                    { "downloaded", downloadedCount },
                    { "skipped", skippedCount },
                    { "needsRestart", needsRestart }
                };
            }
            finally
            {
                try { if (Directory.Exists(stageRoot)) Directory.Delete(stageRoot, true); } catch { }
            }
        }

        bool VerifyTargetExists(string target)
        {
            if (target == "kit-sim") return File.Exists(Path.Combine(_config.ServerSimDir, "MixedArenaHost.exe"));
            if (target == "roster") return File.Exists(Path.Combine(_config.InstallRoot, "champion-roster.json"));
            if (target == "kit-client") return Directory.Exists(Path.Combine(_config.InstallRoot, "kit"));
            return true;
        }

        void ApplyKitSimZip(string zipPath)
        {
            var kitSimDir = Path.Combine(_config.InstallRoot, "kit-sim");
            Directory.CreateDirectory(kitSimDir);
            Directory.CreateDirectory(_config.ServerSimDir);

            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var kitDest = Path.Combine(kitSimDir, entry.Name);
                    entry.ExtractToFile(kitDest, true);

                    if (!string.Equals(entry.Name, "hashes.json", StringComparison.OrdinalIgnoreCase))
                    {
                        var simDest = Path.Combine(_config.ServerSimDir, entry.Name);
                        File.Copy(kitDest, simDest, true);
                    }
                }
            }

            // Ensure runtime DLLs from private/server exist next to MixedArenaHost.exe
            if (Directory.Exists(_config.ServerDir))
            {
                foreach (var dll in Directory.GetFiles(_config.ServerDir, "*.dll"))
                {
                    var dest = Path.Combine(_config.ServerSimDir, Path.GetFileName(dll));
                    if (!File.Exists(dest)) File.Copy(dll, dest, false);
                }
            }
        }

        void ApplyKitClientZip(string zipPath)
        {
            var kitDir = Path.Combine(_config.InstallRoot, "kit");
            Directory.CreateDirectory(kitDir);
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var rel = entry.FullName.Replace('/', '\\').TrimStart('\\');
                    if (rel.StartsWith("kit\\", StringComparison.OrdinalIgnoreCase))
                        rel = rel.Substring(4);
                    var dest = Path.Combine(kitDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    entry.ExtractToFile(dest, true);
                }
            }

            // Sync client-side hot assets (TrainingTrace.dll + VesperArt) into installed private/client if present
            var managed = Path.Combine(_config.ClientDir, @"Battlerite_Data\Managed");
            var traceSrc = Path.Combine(kitDir, "TrainingTrace.dll");
            if (Directory.Exists(managed) && File.Exists(traceSrc))
                File.Copy(traceSrc, Path.Combine(managed, "TrainingTrace.dll"), true);

            var artSrc = Path.Combine(kitDir, "VesperArt");
            var artDst = Path.Combine(_config.ClientDir, "VesperArt");
            if (Directory.Exists(_config.ClientDir) && Directory.Exists(artSrc))
                CopyDirectoryRecursive(artSrc, artDst);
        }

        static void CopyDirectoryRecursive(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(src))
                CopyDirectoryRecursive(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        void SpawnLauncherSwapper(string stageDir)
        {
            var launcherDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            var exePath = Process.GetCurrentProcess().MainModule.FileName;
            var pid = Process.GetCurrentProcess().Id;
            var scriptPath = Path.Combine(Path.GetTempPath(), "bra-swap-" + Guid.NewGuid().ToString("N") + ".cmd");

            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine(":waitloop");
            sb.AppendLine("tasklist /FI \"PID eq " + pid + "\" 2>NUL | find /I \"" + pid + "\" >NUL");
            sb.AppendLine("if \"%ERRORLEVEL%\"==\"0\" (timeout /t 1 /nobreak >NUL & goto waitloop)");
            sb.AppendLine("xcopy /E /Y /I \"" + stageDir + "\\*\" \"" + launcherDir + "\\\" >NUL");
            sb.AppendLine("rmdir /S /Q \"" + stageDir + "\" >NUL 2>&1");
            sb.AppendLine("start \"\" \"" + exePath + "\"");
            sb.AppendLine("del \"%~f0\"");
            File.WriteAllText(scriptPath, sb.ToString(), Encoding.ASCII);

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"" + scriptPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }

        async Task<string> DownloadStringAsync(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "BattleritePrivateArenaLauncher/" + LauncherConstants.LauncherVersion;
            req.Accept = "application/vnd.github+json";
            req.Timeout = 15000;
            if (!string.IsNullOrWhiteSpace(_config.Settings.githubToken))
                req.Headers["Authorization"] = "Bearer " + _config.Settings.githubToken.Trim();

            using (var resp = (HttpWebResponse)await req.GetResponseAsync())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return await sr.ReadToEndAsync();
            }
        }

        async Task DownloadFileAsync(string url, string destinationPath)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "BattleritePrivateArenaLauncher/" + LauncherConstants.LauncherVersion;
            req.Timeout = 60000;
            if (!string.IsNullOrWhiteSpace(_config.Settings.githubToken))
                req.Headers["Authorization"] = "Bearer " + _config.Settings.githubToken.Trim();

            using (var resp = (HttpWebResponse)await req.GetResponseAsync())
            using (var input = resp.GetResponseStream())
            using (var output = File.Create(destinationPath))
            {
                await input.CopyToAsync(output);
            }
        }

        public static string NormalizeVersion(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return "0.0.0";
            var t = tag.Trim();
            if (t.StartsWith("v", StringComparison.OrdinalIgnoreCase)) t = t.Substring(1);
            return t;
        }

        public static int CompareVersions(string a, string b)
        {
            var pa = ParseSemVer(a);
            var pb = ParseSemVer(b);
            for (int i = 0; i < 3; i++)
            {
                if (pa.Item1[i] != pb.Item1[i]) return pa.Item1[i].CompareTo(pb.Item1[i]);
            }
            // Stable > prerelease for same numeric version
            bool aPre = !string.IsNullOrEmpty(pa.Item2);
            bool bPre = !string.IsNullOrEmpty(pb.Item2);
            if (aPre != bPre) return aPre ? -1 : 1;
            return string.Compare(pa.Item2, pb.Item2, StringComparison.OrdinalIgnoreCase);
        }

        static Tuple<int[], string> ParseSemVer(string v)
        {
            var s = NormalizeVersion(v);
            string pre = "";
            int dash = s.IndexOf('-');
            if (dash >= 0) { pre = s.Substring(dash + 1); s = s.Substring(0, dash); }
            var nums = new[] { 0, 0, 0 };
            var parts = s.Split('.');
            for (int i = 0; i < Math.Min(3, parts.Length); i++)
            {
                int n;
                if (int.TryParse(parts[i], out n)) nums[i] = n;
            }
            return Tuple.Create(nums, pre);
        }

        void EmitProgress(string message, int percent)
        {
            var h = ProgressChanged;
            if (h != null) h(message, percent);
        }
    }
}
