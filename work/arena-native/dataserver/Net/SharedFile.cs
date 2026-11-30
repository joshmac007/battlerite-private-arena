using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace DataHost
{
    /// <summary>Reads game files with permissive sharing: other gates, hosts and game clients may hold
    /// Gameplay.go.bin / NetworkStructure.bin / replays open at the same time. Retries locks for up to ~60 s
    /// (the retail DataIO.Load holds Gameplay.go.bin exclusively for several seconds; see specs/concurrency.md).</summary>
    public static class SharedFile
    {
        public const int RetryAttempts = 240, RetryDelayMs = 250;

        public static MemoryStream Open(string path)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        var ms = new MemoryStream((int)Math.Min(fs.Length, int.MaxValue));
                        fs.CopyTo(ms);
                        ms.Position = 0;
                        return ms;
                    }
                }
                catch (IOException) when (attempt < RetryAttempts && File.Exists(path)) { Thread.Sleep(RetryDelayMs); }
            }
        }

        /// <summary>Copies one file with shared reads (retrying locks); the destination is created/overwritten.</summary>
        public static void Copy(string src, string dst)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using (var a = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var b = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None))
                        a.CopyTo(b);
                    return;
                }
                catch (IOException) when (attempt < RetryAttempts && File.Exists(src)) { Thread.Sleep(RetryDelayMs); }
            }
        }
    }

    /// <summary>
    /// Per-process private copy of a game data directory for the retail <c>Gameplay.DataIO.DataIO.Load</c>.
    /// The retail loader opens Gameplay.go.bin and Enums\*.sjson with <c>File.Open(path, FileMode.Open)</c>
    /// (FileAccess.ReadWrite, FileShare.None) for the whole multi-second load. Pointed at a shared folder, that
    /// exclusive handle makes every other process's DataIO.Load / SharedFile read of the same folder fail —
    /// which made ComponentRegistry fall back to raw components (no positions) in concurrent gates.
    /// Loading from a private copy means the exclusive handle never touches a shared file.
    /// </summary>
    public static class RetailDataCopy
    {
        // Folders DataIO.Load does not read (dataserver/data/v409 omits them and loads fine).
        static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "ClientReplays", "AccountVanity", "Localization", "VoiceOver", "Content-Data", "Settings", "cache" };

        public static string Root { get { return Path.Combine(Path.GetTempPath(), "datahost-data"); } }

        /// <summary>Creates a unique copy of <paramref name="dataDir"/> under %TEMP%\datahost-data\&lt;pid&gt;-&lt;guid&gt;.</summary>
        public static string Create(string dataDir)
        {
            CleanStale();
            string dst = Path.Combine(Root, Process.GetCurrentProcess().Id + "-" + Guid.NewGuid().ToString("N"));
            try { CopyDir(dataDir, dst, true); }
            catch { Delete(dst); throw; }
            return dst;
        }

        public static void Delete(string copy)
        {
            if (copy == null) return;
            try { Directory.Delete(copy, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        static void CopyDir(string src, string dst, bool top)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src)) SharedFile.Copy(f, Path.Combine(dst, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(src))
            {
                if (top && Skip.Contains(Path.GetFileName(d))) continue;
                CopyDir(d, Path.Combine(dst, Path.GetFileName(d)), false);
            }
        }

        // Copies left behind by processes that died before Delete.
        static void CleanStale()
        {
            try
            {
                if (!Directory.Exists(Root)) return;
                foreach (var d in Directory.GetDirectories(Root))
                {
                    var name = Path.GetFileName(d); int dash = name.IndexOf('-'); int pid;
                    if (dash <= 0 || !int.TryParse(name.Substring(0, dash), out pid)) continue;
                    bool alive; try { using (Process.GetProcessById(pid)) alive = true; } catch (ArgumentException) { alive = false; }
                    if (!alive || Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddHours(-12)) Delete(d);
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
