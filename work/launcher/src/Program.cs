using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace BattleriteArenaLauncher
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string explicitRoot = null;
            string initialInvite = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--root" && i + 1 < args.Length) explicitRoot = args[++i];
                else if (args[i].StartsWith("bra://", StringComparison.OrdinalIgnoreCase) ||
                         args[i].StartsWith("BRA@", StringComparison.OrdinalIgnoreCase))
                    initialInvite = args[i];
            }

            var root = LauncherConfig.ResolveInstallRoot(explicitRoot);
            var config = new LauncherConfig(root);

            using (var form = new MainLauncherForm(config, initialInvite))
            {
                Application.Run(form);
            }
        }
    }

    sealed class MainLauncherForm : Form
    {
        readonly LauncherConfig _config;
        readonly string _initialInvite;
        readonly WebView2 _webView;
        BridgeController _bridge;

        public MainLauncherForm(LauncherConfig config, string initialInvite)
        {
            _config = config;
            _initialInvite = initialInvite;

            Text = LauncherConstants.AppName + " — v" + LauncherConstants.LauncherVersion;
            Width = 1320;
            Height = 840;
            MinimumSize = new Size(1040, 680);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(11, 14, 20);

            _webView = new WebView2
            {
                Dock = DockStyle.Fill,
                DefaultBackgroundColor = Color.FromArgb(11, 14, 20)
            };
            Controls.Add(_webView);

            Load += async (s, e) => await InitializeWebViewAsync();
            FormClosing += (s, e) => { if (_bridge != null) _bridge.Dispose(); };
        }

        async Task InitializeWebViewAsync()
        {
            try
            {
                var userDataDir = Path.Combine(_config.CacheDir, "webview2");
                Directory.CreateDirectory(userDataDir);
                var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                await _webView.EnsureCoreWebView2Async(env);

                _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                _webView.CoreWebView2.Settings.AreDevToolsEnabled = true;

                _bridge = new BridgeController(
                    _config,
                    EmitEventToJs,
                    BrowseFolder,
                    CopyTextToClipboard,
                    () => BeginInvoke((Action)Close));

                _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;

                var uiDir = ResolveUiDirectory();
                if (!string.IsNullOrEmpty(uiDir))
                {
                    _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                        "launcher.local", uiDir, CoreWebView2HostResourceAccessKind.Allow);
                    var startUrl = "https://launcher.local/index.html";
                    if (!string.IsNullOrEmpty(_initialInvite))
                        startUrl += "?invite=" + Uri.EscapeDataString(_initialInvite);
                    _webView.CoreWebView2.Navigate(startUrl);
                }
                else
                {
                    _webView.CoreWebView2.NavigateToString(
                        "<html><body style='background:#0b0e14;color:#e6edf3;font-family:Segoe UI;padding:40px'><h2>UI bundle not found</h2><p>Run <code>work\\launcher\\build_launcher.ps1</code> to build the launcher UI.</p></body></html>");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Could not initialize Microsoft Edge WebView2.\n\n" + ex.Message +
                    "\n\nInstall the Evergreen WebView2 Runtime from Microsoft if it is missing.",
                    LauncherConstants.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        string ResolveUiDirectory()
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var candidates = new[]
            {
                Path.Combine(baseDir, "ui"),
                Path.Combine(_config.InstallRoot, "launcher", "ui"),
                Path.Combine(_config.InstallRoot, @"work\launcher\ui\dist")
            };
            foreach (var c in candidates)
            {
                if (File.Exists(Path.Combine(c, "index.html"))) return c;
            }
            return "";
        }

        async void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var raw = e.TryGetWebMessageAsString();
                var req = JsonUtil.DeserializeDict(raw);
                var reqId = JsonUtil.GetString(req, "id");
                var method = JsonUtil.GetString(req, "method");
                var p = req.ContainsKey("params") ? req["params"] as Dictionary<string, object> : new Dictionary<string, object>();

                try
                {
                    var result = await _bridge.HandleRpcAsync(method, p);
                    PostToJs(new Dictionary<string, object>
                    {
                        { "type", "rpcResponse" },
                        { "id", reqId },
                        { "ok", true },
                        { "result", result }
                    });
                }
                catch (Exception ex)
                {
                    PostToJs(new Dictionary<string, object>
                    {
                        { "type", "rpcResponse" },
                        { "id", reqId },
                        { "ok", false },
                        { "error", ex.Message }
                    });
                }
            }
            catch { }
        }

        void EmitEventToJs(string eventName, object payload)
        {
            PostToJs(new Dictionary<string, object>
            {
                { "type", "event" },
                { "event", eventName },
                { "payload", payload }
            });
        }

        void PostToJs(object obj)
        {
            if (IsDisposed || _webView == null || _webView.CoreWebView2 == null) return;
            var json = JsonUtil.Serialize(obj);
            try
            {
                if (InvokeRequired)
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (!IsDisposed && _webView.CoreWebView2 != null)
                            _webView.CoreWebView2.PostWebMessageAsString(json);
                    }));
                }
                else
                {
                    _webView.CoreWebView2.PostWebMessageAsString(json);
                }
            }
            catch { }
        }

        string BrowseFolder()
        {
            string selected = "";
            Invoke((Action)(() =>
            {
                using (var dlg = new FolderBrowserDialog())
                {
                    dlg.Description = "Pick your Steam Battlerite folder (contains Battlerite.exe)";
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                        selected = dlg.SelectedPath;
                }
            }));
            return selected;
        }

        void CopyTextToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Invoke((Action)(() =>
            {
                try { Clipboard.SetText(text); } catch { }
            }));
        }
    }
}
