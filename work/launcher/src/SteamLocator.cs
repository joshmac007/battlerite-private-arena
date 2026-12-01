using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace BattleriteArenaLauncher
{
    public static class SteamLocator
    {
        public static List<string> GetSteamLibraries()
        {
            var roots = new List<string>();
            TryAddReg(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath", roots);
            TryAddReg(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", roots);
            TryAddReg(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath", roots);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(pf86)) roots.Add(Path.Combine(pf86, "Steam"));

            var libs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(r) || !Directory.Exists(r)) continue;
                var full = Path.GetFullPath(r).TrimEnd('\\');
                libs.Add(full);
                var vdf = Path.Combine(full, @"steamapps\libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                try
                {
                    foreach (var line in File.ReadAllLines(vdf))
                    {
                        var m = Regex.Match(line, "^\\s*\"(?:path|\\d+)\"\\s+\"([^\"]+)\"\\s*$");
                        if (!m.Success) continue;
                        var candidate = m.Groups[1].Value.Replace(@"\\", @"\").Replace('/', '\\');
                        if (Directory.Exists(candidate)) libs.Add(Path.GetFullPath(candidate).TrimEnd('\\'));
                    }
                }
                catch { }
            }
            return libs.ToList();
        }

        static void TryAddReg(RegistryKey hive, string subKey, string valueName, List<string> list)
        {
            try
            {
                using (var key = hive.OpenSubKey(subKey))
                {
                    var val = key != null ? key.GetValue(valueName) as string : null;
                    if (!string.IsNullOrWhiteSpace(val)) list.Add(val.Replace('/', '\\'));
                }
            }
            catch { }
        }

        public static string FindBattleriteInstall(string preferredPath = null)
        {
            if (!string.IsNullOrWhiteSpace(preferredPath) && File.Exists(Path.Combine(preferredPath, "Battlerite.exe")))
                return Path.GetFullPath(preferredPath).TrimEnd('\\');

            foreach (var lib in GetSteamLibraries())
            {
                var candidate = Path.Combine(lib, @"steamapps\common\Battlerite");
                if (File.Exists(Path.Combine(candidate, "Battlerite.exe")))
                    return Path.GetFullPath(candidate).TrimEnd('\\');
            }
            return "";
        }

        public static string GetBattleriteBuild(string steamGamePath)
        {
            if (string.IsNullOrWhiteSpace(steamGamePath)) return "";
            try
            {
                var commonDir = Directory.GetParent(steamGamePath);
                var steamApps = commonDir != null ? commonDir.Parent : null;
                if (steamApps == null) return "";
                var manifest = Path.Combine(steamApps.FullName, "appmanifest_504370.acf");
                if (!File.Exists(manifest)) return "";
                var text = File.ReadAllText(manifest);
                var m = Regex.Match(text, "\"buildid\"\\s+\"(\\d+)\"");
                return m.Success ? m.Groups[1].Value : "";
            }
            catch
            {
                return "";
            }
        }

        public static bool IsInsidePath(string path, string parent)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(parent)) return false;
            var a = Path.GetFullPath(path).TrimEnd('\\') + "\\";
            var b = Path.GetFullPath(parent).TrimEnd('\\') + "\\";
            return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
        }

        public static string ValidateInstallFolder(string target)
        {
            if (string.IsNullOrWhiteSpace(target)) return "Pick an install folder.";
            string full;
            try { full = Path.GetFullPath(target).TrimEnd('\\'); }
            catch { return "Invalid folder path."; }

            foreach (var lib in GetSteamLibraries())
            {
                if (IsInsidePath(full, lib))
                    return "Cannot install inside a Steam library (" + lib + "). Pick a folder outside Steam, e.g. C:\\Games\\Battlerite Private Arena.";
            }

            var blocked = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.Windows)
            };
            foreach (var b in blocked)
            {
                if (!string.IsNullOrWhiteSpace(b) && IsInsidePath(full, b))
                    return "Pick a folder outside " + b + " so the launcher can update without UAC prompts.";
            }
            return "";
        }

        public static InstallStatus GetInstallStatus(LauncherConfig config)
        {
            var steam = FindBattleriteInstall(config.Settings.steamInstallPath);
            var build = GetBattleriteBuild(steam);
            int replayCount = 0;
            try
            {
                if (Directory.Exists(config.ReplaysArchiveDir))
                    replayCount = Directory.GetFiles(config.ReplaysArchiveDir, "*.clientreplay").Length;
            }
            catch { }

            return new InstallStatus
            {
                installRoot = config.InstallRoot,
                clientInstalled = File.Exists(Path.Combine(config.ClientDir, "Battlerite.exe")),
                simHostInstalled = File.Exists(Path.Combine(config.ServerSimDir, "MixedArenaHost.exe")),
                steamPath = steam,
                steamBuild = build,
                steamBuildMatches = string.IsNullOrEmpty(build) ? !string.IsNullOrEmpty(steam) : build == LauncherConstants.RequiredSteamBuild,
                installedVersion = config.InstalledManifest != null && !string.IsNullOrEmpty(config.InstalledManifest.version)
                    ? config.InstalledManifest.version
                    : LauncherConstants.LauncherVersion,
                simBuildHash = config.ComputeSimBuildHash(),
                archivedReplayCount = replayCount
            };
        }
    }
}
