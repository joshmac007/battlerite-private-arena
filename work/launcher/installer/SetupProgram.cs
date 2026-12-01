using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using BattleriteArenaLauncher;

namespace BattleriteArenaSetup
{
    public class SetupOptions
    {
        public string InstallDir = @"C:\Games\Battlerite Private Arena";
        public string SteamDir = "";
        public string LocalReleaseDir = "";
        public string GitHubApiBase = "https://api.github.com";
        public string Channel = "stable";
        public bool AddFirewall = true;
        public bool CreateDesktopShortcut = true;
        public bool CreateStartMenuShortcut = true;
        public bool RegisterUriProtocol = true;
        public bool Silent = false;
        public bool Uninstall = false;
        public bool SkipClientCopy = false; // for fast automated testing
        public bool LaunchAfter = true;
    }

    static class SetupProgram
    {
        [STAThread]
        static int Main(string[] args)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            var opts = ParseArgs(args);

            if (opts.Uninstall)
            {
                return RunUninstall(opts);
            }

            if (opts.Silent)
            {
                try
                {
                    var engine = new SetupEngine(opts, (msg, pct) => Console.WriteLine("[{0}%] {1}", pct, msg));
                    engine.RunAsync().GetAwaiter().GetResult();
                    Console.WriteLine("Setup completed successfully.");
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Setup failed: " + ex.Message);
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var form = new SetupWizardForm(opts))
            {
                Application.Run(form);
                return form.Succeeded ? 0 : 1;
            }
        }

        static SetupOptions ParseArgs(string[] args)
        {
            var o = new SetupOptions();
            var exeDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if (File.Exists(Path.Combine(exeDir, "manifest.json")))
                o.LocalReleaseDir = exeDir;

            for (int i = 0; i < args.Length; i++)
            {
                var a = args[i];
                if (a == "--install-dir" && i + 1 < args.Length) o.InstallDir = args[++i];
                else if (a == "--steam-dir" && i + 1 < args.Length) o.SteamDir = args[++i];
                else if (a == "--local-release" && i + 1 < args.Length) o.LocalReleaseDir = args[++i];
                else if (a == "--github-api" && i + 1 < args.Length) o.GitHubApiBase = args[++i];
                else if (a == "--channel" && i + 1 < args.Length) o.Channel = args[++i];
                else if (a == "--silent") { o.Silent = true; o.LaunchAfter = false; }
                else if (a == "--uninstall") o.Uninstall = true;
                else if (a == "--skip-firewall") o.AddFirewall = false;
                else if (a == "--skip-client-copy") o.SkipClientCopy = true;
                else if (a == "--no-shortcuts") { o.CreateDesktopShortcut = false; o.CreateStartMenuShortcut = false; }
                else if (a == "--no-uri") o.RegisterUriProtocol = false;
            }
            if (string.IsNullOrEmpty(o.SteamDir))
                o.SteamDir = SteamLocator.FindBattleriteInstall();
            return o;
        }

        static int RunUninstall(SetupOptions opts)
        {
            if (!opts.Silent)
            {
                var ans = MessageBox.Show(
                    "Uninstall Battlerite Private Arena from:\n" + opts.InstallDir + "\n\nYour Steam installation of Battlerite will NOT be touched.",
                    "Uninstall Battlerite Private Arena", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (ans != DialogResult.Yes) return 0;
            }
            try
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + LauncherConstants.UriScheme, false); } catch { }
                try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\BattleritePrivateArena", false); } catch { }
                var desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Battlerite Private Arena.lnk");
                if (File.Exists(desktopLnk)) File.Delete(desktopLnk);
                var startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Battlerite Private Arena");
                if (Directory.Exists(startDir)) Directory.Delete(startDir, true);

                // Delete install folder via detached cmd so Setup.exe itself can be removed if living inside it
                var script = Path.Combine(Path.GetTempPath(), "bra-uninst-" + Guid.NewGuid().ToString("N") + ".cmd");
                File.WriteAllText(script, "@echo off\r\ntimeout /t 2 /nobreak >nul\r\nrmdir /S /Q \"" + opts.InstallDir + "\" >nul 2>&1\r\ndel \"%~f0\"\r\n");
                Process.Start(new ProcessStartInfo { FileName = "cmd.exe", Arguments = "/c \"" + script + "\"", UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });

                if (!opts.Silent) MessageBox.Show("Battlerite Private Arena has been uninstalled.", "Uninstall Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            catch (Exception ex)
            {
                if (!opts.Silent) MessageBox.Show("Uninstall error: " + ex.Message, "Uninstall Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }

    public class SetupEngine
    {
        readonly SetupOptions _opts;
        readonly Action<string, int> _log;

        public SetupEngine(SetupOptions opts, Action<string, int> log)
        {
            _opts = opts;
            _log = log ?? ((m, p) => { });
        }

        public async Task RunAsync()
        {
            var pathErr = SteamLocator.ValidateInstallFolder(_opts.InstallDir);
            if (!string.IsNullOrEmpty(pathErr)) throw new InvalidOperationException(pathErr);

            var installDir = Path.GetFullPath(_opts.InstallDir).TrimEnd('\\');
            _log("Validating Steam Battlerite installation...", 5);

            var steamDir = SteamLocator.FindBattleriteInstall(_opts.SteamDir);
            if (!_opts.SkipClientCopy)
            {
                if (string.IsNullOrEmpty(steamDir))
                    throw new InvalidOperationException("Battlerite Steam installation not found. Install Battlerite in Steam or select its folder.");
                var build = SteamLocator.GetBattleriteBuild(steamDir);
                if (!string.IsNullOrEmpty(build) && build != LauncherConstants.RequiredSteamBuild)
                    throw new InvalidOperationException("Your Battlerite is build " + build + ", but this release requires build " + LauncherConstants.RequiredSteamBuild + ". Update Battlerite in Steam and retry.");
                _log("Found Steam Battlerite at " + steamDir + " (build " + (string.IsNullOrEmpty(build) ? "verified" : build) + ")", 10);

                var drive = new DriveInfo(Path.GetPathRoot(installDir));
                if (!File.Exists(Path.Combine(installDir, @"private\client\Battlerite.exe")) && drive.AvailableFreeSpace < (long)(3.2 * 1024 * 1024 * 1024))
                    throw new InvalidOperationException(string.Format("Not enough free space on {0} ({1:N1} GB free; at least 3.2 GB required).", drive.Name, drive.AvailableFreeSpace / (1024.0 * 1024 * 1024)));
            }

            Directory.CreateDirectory(installDir);

            // 1. Acquire release manifest & payloads (local release folder OR GitHub Releases)
            ReleaseManifest manifest;
            string payloadDir;
            bool cleanupPayloadDir = false;

            if (!string.IsNullOrWhiteSpace(_opts.LocalReleaseDir) && File.Exists(Path.Combine(_opts.LocalReleaseDir, "manifest.json")))
            {
                _log("Loading release manifest from local bundle: " + _opts.LocalReleaseDir, 15);
                manifest = JsonUtil.Deserialize<ReleaseManifest>(File.ReadAllText(Path.Combine(_opts.LocalReleaseDir, "manifest.json"), Encoding.UTF8));
                payloadDir = _opts.LocalReleaseDir;
            }
            else
            {
                _log("Fetching latest " + _opts.Channel + " release from GitHub (joshmac007/battlerite-private-arena)...", 15);
                payloadDir = Path.Combine(Path.GetTempPath(), "bra-setup-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(payloadDir);
                cleanupPayloadDir = true;

                var tempCfg = new LauncherConfig(installDir);
                tempCfg.Settings.githubApiBase = _opts.GitHubApiBase;
                tempCfg.Settings.updateChannel = _opts.Channel;
                var updater = new GitHubUpdater(tempCfg);
                var check = await updater.CheckForUpdatesAsync(_opts.Channel);
                if (!string.IsNullOrEmpty(check.error) || check.manifest == null)
                    throw new InvalidOperationException("Could not download release from GitHub: " + (check.error ?? "no manifest"));
                manifest = check.manifest;
                _log("Found release v" + manifest.version + " (" + manifest.payloads.Count + " payloads)", 22);

                int idx = 0;
                foreach (var p in manifest.payloads)
                {
                    idx++;
                    int pct = 22 + (int)(idx * 25.0 / Math.Max(1, manifest.payloads.Count));
                    _log("Downloading " + p.name + "...", pct);
                    var dest = Path.Combine(payloadDir, Path.GetFileName(p.name));
                    await DownloadFileAsync(p.url, dest);
                    if (!string.IsNullOrEmpty(p.sha256))
                    {
                        var actual = JsonUtil.Sha256File(dest);
                        if (!string.Equals(actual, p.sha256, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("SHA-256 verification failed for " + p.name);
                    }
                }
            }

            try
            {
                // 2. Extract payloads into installDir
                _log("Extracting launcher, sim host, and client mod payloads...", 50);
                foreach (var p in manifest.payloads)
                {
                    var file = Path.Combine(payloadDir, Path.GetFileName(p.name));
                    if (!File.Exists(file)) throw new FileNotFoundException("Missing release payload: " + file);
                    if (!string.IsNullOrEmpty(p.sha256))
                    {
                        var actual = JsonUtil.Sha256File(file);
                        if (!string.Equals(actual, p.sha256, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("SHA-256 mismatch for " + p.name);
                    }

                    if (p.target == "launcher")
                    {
                        var launcherDir = Path.Combine(installDir, "launcher");
                        Directory.CreateDirectory(launcherDir);
                        ExtractZipOverwrite(file, launcherDir);
                    }
                    else if (p.target == "kit-sim")
                    {
                        var kitSim = Path.Combine(installDir, "kit-sim");
                        Directory.CreateDirectory(kitSim);
                        ExtractZipOverwrite(file, kitSim);
                    }
                    else if (p.target == "kit-client")
                    {
                        ExtractZipOverwrite(file, installDir);
                    }
                    else if (p.target == "roster")
                    {
                        File.Copy(file, Path.Combine(installDir, "champion-roster.json"), true);
                    }
                }

                // Copy Setup.exe itself for Add/Remove Programs uninstaller
                try
                {
                    var selfExe = Process.GetCurrentProcess().MainModule.FileName;
                    var destSetup = Path.Combine(installDir, "BattleriteArenaSetup.exe");
                    if (!string.Equals(Path.GetFullPath(selfExe), Path.GetFullPath(destSetup), StringComparison.OrdinalIgnoreCase))
                        File.Copy(selfExe, destSetup, true);
                }
                catch { }

                // 3. Copy & patch private Battlerite client (~2.5 GB) via InstallSimArena.ps1
                if (!_opts.SkipClientCopy)
                {
                    _log("Setting up private Battlerite client copy (~2.5 GB, Steam install untouched)...", 62);
                    var script = Path.Combine(installDir, "InstallSimArena.ps1");
                    if (!File.Exists(script))
                        throw new FileNotFoundException("InstallSimArena.ps1 missing from release payload.");
                    await RunPowerShellInstallAsync(installDir, script, steamDir);
                    _log("Private Battlerite client and sim host verified!", 85);
                }
                else
                {
                    _log("Skipped 2.5 GB client copy (--skip-client-copy).", 85);
                }

                // 4. Persist installed manifest + Steam path in LauncherConfig
                var cfg = new LauncherConfig(installDir);
                if (!string.IsNullOrEmpty(steamDir))
                {
                    cfg.Settings.steamInstallPath = steamDir;
                    cfg.Settings.updateChannel = _opts.Channel;
                    cfg.Settings.githubApiBase = _opts.GitHubApiBase;
                    cfg.SaveSettings(cfg.Settings);
                }
                if (manifest.fileHashes == null) manifest.fileHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in manifest.payloads)
                    if (!string.IsNullOrEmpty(p.sha256)) manifest.fileHashes[p.name] = p.sha256;
                cfg.SaveInstalledManifest(manifest);

                // 5. Windows Firewall rules (Hamachi Public profile!)
                if (_opts.AddFirewall)
                {
                    _log("Configuring Windows Firewall rules for Host UDP 54373 and Lobby/Browser 54374...", 90);
                    ConfigureFirewall(installDir);
                }

                // 6. Shortcuts, bra:// protocol, and Add/Remove Programs entry
                var launcherExe = Path.Combine(installDir, @"launcher\BattleriteArenaLauncher.exe");
                if (_opts.RegisterUriProtocol && File.Exists(launcherExe))
                {
                    _log("Registering bra:// Discord invite protocol handler...", 94);
                    RegisterProtocolHandler(launcherExe);
                }

                if (_opts.CreateDesktopShortcut && File.Exists(launcherExe))
                {
                    var desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Battlerite Private Arena.lnk");
                    CreateShortcut(desktopLnk, launcherExe, installDir, "Battlerite Private Arena Launcher");
                }
                if (_opts.CreateStartMenuShortcut && File.Exists(launcherExe))
                {
                    var startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Battlerite Private Arena");
                    Directory.CreateDirectory(startDir);
                    CreateShortcut(Path.Combine(startDir, "Battlerite Private Arena.lnk"), launcherExe, installDir, "Battlerite Private Arena Launcher");
                }

                RegisterUninstaller(installDir, manifest.version);
                _log("Installation complete! Ready to play Battlerite Private Arena v" + manifest.version + ".", 100);
            }
            finally
            {
                if (cleanupPayloadDir) { try { Directory.Delete(payloadDir, true); } catch { } }
            }
        }

        static void ExtractZipOverwrite(string zipPath, string destDir)
        {
            Directory.CreateDirectory(destDir);
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var dest = Path.Combine(destDir, entry.FullName.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    entry.ExtractToFile(dest, true);
                }
            }
        }

        async Task RunPowerShellInstallAsync(string installDir, string scriptPath, string steamDir)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\" -SteamInstall \"" + steamDir + "\"",
                WorkingDirectory = installDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            var err = new StringBuilder();
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) _log("  " + e.Data, 72); };
                p.ErrorDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lock (err) err.AppendLine(e.Data); };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                await Task.Run(() => p.WaitForExit());
                if (p.ExitCode != 0)
                    throw new InvalidOperationException("Private client setup failed: " + err.ToString().Trim());
            }
        }

        void ConfigureFirewall(string installDir)
        {
            var hostExe = Path.Combine(installDir, @"private\server-sim\MixedArenaHost.exe");
            var launcherExe = Path.Combine(installDir, @"launcher\BattleriteArenaLauncher.exe");
            var cmds = new[]
            {
                string.Format("netsh advfirewall firewall delete rule name=\"{0}\" >nul 2>&1", LauncherConstants.FirewallRuleGame),
                string.Format("netsh advfirewall firewall add rule name=\"{0}\" dir=in action=allow program=\"{1}\" protocol=UDP localport={2} profile=any",
                    LauncherConstants.FirewallRuleGame, hostExe, LauncherConstants.DefaultGamePort),
                string.Format("netsh advfirewall firewall delete rule name=\"{0}\" >nul 2>&1", LauncherConstants.FirewallRuleLobbyUdp),
                string.Format("netsh advfirewall firewall add rule name=\"{0}\" dir=in action=allow program=\"{1}\" protocol=UDP localport={2} profile=any",
                    LauncherConstants.FirewallRuleLobbyUdp, launcherExe, LauncherConstants.DefaultLobbyPort),
                string.Format("netsh advfirewall firewall delete rule name=\"{0}\" >nul 2>&1", LauncherConstants.FirewallRuleLobbyTcp),
                string.Format("netsh advfirewall firewall add rule name=\"{0}\" dir=in action=allow program=\"{1}\" protocol=TCP localport={2} profile=any",
                    LauncherConstants.FirewallRuleLobbyTcp, launcherExe, LauncherConstants.DefaultLobbyPort)
            };

            try
            {
                bool isAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c " + string.Join(" & ", cmds),
                    UseShellExecute = !isAdmin,
                    Verb = isAdmin ? "" : "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                    CreateNoWindow = isAdmin
                };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit(15000);
                }
            }
            catch
            {
                _log("  Firewall rule step skipped (can be applied anytime from Doctor & Settings).", 92);
            }
        }

        static void RegisterProtocolHandler(string launcherExe)
        {
            using (var root = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + LauncherConstants.UriScheme))
            {
                root.SetValue("", "URL:Battlerite Private Arena Invite");
                root.SetValue("URL Protocol", "");
                using (var cmd = root.CreateSubKey(@"shell\open\command"))
                {
                    cmd.SetValue("", "\"" + launcherExe + "\" \"%1\"");
                }
            }
        }

        static void RegisterUninstaller(string installDir, string version)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\BattleritePrivateArena"))
            {
                key.SetValue("DisplayName", LauncherConstants.AppName);
                key.SetValue("DisplayVersion", version ?? LauncherConstants.LauncherVersion);
                key.SetValue("Publisher", "joshmac007 (Battlerite Private Arena)");
                key.SetValue("InstallLocation", installDir);
                key.SetValue("UninstallString", "\"" + Path.Combine(installDir, "BattleriteArenaSetup.exe") + "\" --uninstall --install-dir \"" + installDir + "\"");
                key.SetValue("NoModify", 1);
                key.SetValue("NoRepair", 1);
            }
        }

        static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string description)
        {
            try
            {
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                dynamic shell = Activator.CreateInstance(shellType);
                dynamic lnk = shell.CreateShortcut(shortcutPath);
                lnk.TargetPath = targetPath;
                lnk.WorkingDirectory = workingDir;
                lnk.Description = description;
                lnk.Save();
            }
            catch { }
        }

        static async Task DownloadFileAsync(string url, string dest)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "BattleritePrivateArenaSetup/" + LauncherConstants.LauncherVersion;
            req.Timeout = 60000;
            using (var resp = (HttpWebResponse)await req.GetResponseAsync())
            using (var input = resp.GetResponseStream())
            using (var output = File.Create(dest))
            {
                await input.CopyToAsync(output);
            }
        }
    }

    sealed class SetupWizardForm : Form
    {
        readonly SetupOptions _opts;
        readonly TextBox _txtInstall;
        readonly TextBox _txtSteam;
        readonly CheckBox _chkFirewall;
        readonly CheckBox _chkDesktop;
        readonly CheckBox _chkLaunch;
        readonly ComboBox _cmbChannel;
        readonly ProgressBar _progress;
        readonly TextBox _logBox;
        readonly Button _btnInstall;
        readonly Button _btnClose;

        public bool Succeeded { get; private set; }

        public SetupWizardForm(SetupOptions opts)
        {
            _opts = opts;
            Text = "Battlerite Private Arena — Installer";
            ClientSize = new Size(640, 520);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(11, 14, 20);
            ForeColor = Color.FromArgb(241, 245, 249);
            Font = new Font("Segoe UI", 9.5f);

            var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = Color.FromArgb(18, 24, 36) };
            header.Controls.Add(new Label
            {
                Text = "BATTLERITE PRIVATE ARENA INSTALLER",
                Location = new Point(20, 14),
                AutoSize = true,
                Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                ForeColor = Color.FromArgb(240, 179, 74)
            });
            header.Controls.Add(new Label
            {
                Text = "Links to GitHub Releases · Installs private copy outside Steam · Configures Hamachi Firewall",
                Location = new Point(22, 42),
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = Color.FromArgb(156, 172, 196)
            });
            Controls.Add(header);

            int y = 88;
            Controls.Add(new Label { Text = "Install Folder (outside Steam & Program Files, ~3 GB free):", Location = new Point(20, y), AutoSize = true, ForeColor = Color.FromArgb(184, 197, 217) });
            y += 22;
            _txtInstall = new TextBox { Text = opts.InstallDir, Location = new Point(20, y), Width = 495, BackColor = Color.FromArgb(22, 29, 43), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            var btnBrowseInst = MakeBtn("Browse...", new Point(525, y - 1), 95, false);
            btnBrowseInst.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog { Description = "Pick a folder OUTSIDE Steam" })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                        _txtInstall.Text = Path.Combine(dlg.SelectedPath, "Battlerite Private Arena");
                }
            };
            Controls.Add(_txtInstall);
            Controls.Add(btnBrowseInst);

            y += 38;
            Controls.Add(new Label { Text = "Steam Battlerite Folder (Build 25058153 — untouched, read-only source):", Location = new Point(20, y), AutoSize = true, ForeColor = Color.FromArgb(184, 197, 217) });
            y += 22;
            _txtSteam = new TextBox { Text = opts.SteamDir, Location = new Point(20, y), Width = 495, BackColor = Color.FromArgb(22, 29, 43), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            var btnBrowseSteam = MakeBtn("Browse...", new Point(525, y - 1), 95, false);
            btnBrowseSteam.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog { Description = "Select your Steam Battlerite folder (contains Battlerite.exe)" })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                        _txtSteam.Text = dlg.SelectedPath;
                }
            };
            Controls.Add(_txtSteam);
            Controls.Add(btnBrowseSteam);

            y += 38;
            Controls.Add(new Label { Text = "GitHub Release Channel:", Location = new Point(20, y + 3), AutoSize = true, ForeColor = Color.FromArgb(184, 197, 217) });
            _cmbChannel = new ComboBox { Location = new Point(175, y), Width = 170, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Color.FromArgb(22, 29, 43), ForeColor = Color.White };
            _cmbChannel.Items.AddRange(new object[] { "stable", "experimental" });
            _cmbChannel.SelectedItem = opts.Channel == "experimental" ? "experimental" : "stable";
            Controls.Add(_cmbChannel);

            _chkFirewall = new CheckBox { Text = "Add Windows Firewall rules (Hamachi UDP 54373 & Lobby 54374)", Checked = opts.AddFirewall, Location = new Point(20, y + 32), AutoSize = true };
            _chkDesktop = new CheckBox { Text = "Create Desktop & Start Menu shortcuts + bra:// Discord links", Checked = opts.CreateDesktopShortcut, Location = new Point(20, y + 56), AutoSize = true };
            _chkLaunch = new CheckBox { Text = "Launch Battlerite Private Arena when finished", Checked = opts.LaunchAfter, Location = new Point(20, y + 80), AutoSize = true };
            Controls.Add(_chkFirewall);
            Controls.Add(_chkDesktop);
            Controls.Add(_chkLaunch);

            y += 112;
            _progress = new ProgressBar { Location = new Point(20, y), Size = new Size(600, 18), Minimum = 0, Maximum = 100 };
            Controls.Add(_progress);

            y += 26;
            _logBox = new TextBox
            {
                Location = new Point(20, y),
                Size = new Size(600, 118),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(15, 20, 30),
                ForeColor = Color.FromArgb(184, 197, 217),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 8.5f)
            };
            Controls.Add(_logBox);

            y += 128;
            _btnInstall = MakeBtn("Install Battlerite Private Arena", new Point(360, y), 260, true);
            _btnClose = MakeBtn("Cancel", new Point(255, y), 95, false);
            _btnClose.Click += (s, e) => Close();
            _btnInstall.Click += async (s, e) => await StartInstallAsync();
            Controls.Add(_btnInstall);
            Controls.Add(_btnClose);

            AppendLog(string.IsNullOrEmpty(opts.LocalReleaseDir)
                ? "Ready. Installer will fetch the latest release from GitHub."
                : "Ready. Local release bundle detected at " + opts.LocalReleaseDir);
        }

        static Button MakeBtn(string text, Point loc, int width, bool primary)
        {
            var b = new Button
            {
                Text = text,
                Location = loc,
                Size = new Size(width, 32),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                BackColor = primary ? Color.FromArgb(240, 179, 74) : Color.FromArgb(30, 40, 59),
                ForeColor = primary ? Color.FromArgb(9, 12, 18) : Color.White,
                Font = new Font("Segoe UI", 9.5f, primary ? FontStyle.Bold : FontStyle.Regular)
            };
            b.FlatAppearance.BorderColor = primary ? Color.FromArgb(255, 209, 117) : Color.FromArgb(58, 76, 110);
            return b;
        }

        void AppendLog(string msg)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => AppendLog(msg))); return; }
            _logBox.AppendText(msg + Environment.NewLine);
        }

        async Task StartInstallAsync()
        {
            _opts.InstallDir = _txtInstall.Text.Trim();
            _opts.SteamDir = _txtSteam.Text.Trim();
            _opts.Channel = Convert.ToString(_cmbChannel.SelectedItem ?? "stable");
            _opts.AddFirewall = _chkFirewall.Checked;
            _opts.CreateDesktopShortcut = _chkDesktop.Checked;
            _opts.CreateStartMenuShortcut = _chkDesktop.Checked;
            _opts.RegisterUriProtocol = _chkDesktop.Checked;
            _opts.LaunchAfter = _chkLaunch.Checked;

            _btnInstall.Enabled = false;
            _btnClose.Enabled = false;

            try
            {
                var engine = new SetupEngine(_opts, (msg, pct) =>
                {
                    BeginInvoke((Action)(() =>
                    {
                        _progress.Value = Math.Max(0, Math.Min(100, pct));
                        _logBox.AppendText(msg + Environment.NewLine);
                    }));
                });
                await engine.RunAsync();
                Succeeded = true;
                _btnClose.Text = "Finish";
                _btnClose.Enabled = true;

                if (_opts.LaunchAfter)
                {
                    var exe = Path.Combine(_opts.InstallDir, @"launcher\BattleriteArenaLauncher.exe");
                    if (File.Exists(exe))
                        Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe) });
                    Close();
                }
            }
            catch (Exception ex)
            {
                AppendLog("ERROR: " + ex.Message);
                MessageBox.Show(ex.Message, "Install Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _btnInstall.Enabled = true;
                _btnClose.Enabled = true;
            }
        }
    }
}
