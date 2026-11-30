// FeelProbe: side-by-side "feel" measurements of client recordings (retail v410/v409 vs private host). specs/feel.md.
//
//   FeelProbe.exe [--retail <dir>] [--old409 <dir>] [--private <mixed-test dir>] [--runs a,b] [--maxPrivate N] [--out <json>]
//
// Every .clientreplay also holds the recording client's own input frames (record kind 3, FeelRecords.cs), on the same client
// clock as the receive stamp of each server message. Per recording this gives, for the local hero:
//   cadence   world envelope tick/ms steps, receive-stamp spacing and one-way jitter, client frame dt
//   clock     LastCommandTime (server echo of the last executed command, client clock) vs input frame ends and receive stamps
//   movement  server step vs Velocity*dLastCommandTime and vs Velocity*dms; client-side re-prediction error (frames between two
//             LastCommandTimes run through the Locomotion model from the previous server pose)
//   casts     press edge -> client cast counter -> server cast start (IsCasting) -> release; windup vs ceil(30*CastTime)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using MathCore;

namespace DataHost.Feel
{
    static class FeelProbe
    {
        static readonly TextWriter Out = TextWriter.Synchronized(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        static string Arg(string[] a, string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

        // ------------------------------------------------------------------ per-recording samples
        sealed class Acc
        {
            public string Set; public int Files, Envelopes, Frames, Casts;
            public List<double> DMs = new List<double>(), DTick = new List<double>(), MsDrift = new List<double>(), Arrive = new List<double>(), ArriveJitter = new List<double>(),
                FrameDt = new List<double>(), FramesPerTick = new List<double>(), DLct = new List<double>(), LoopLag = new List<double>(), LatencyField = new List<double>(),
                LctToFrameEnd = new List<double>(), AckAge = new List<double>(), AckBehind = new List<double>(),
                ResCmd = new List<double>(), ResMs = new List<double>(), PredErr = new List<double>(), PredErrMoving = new List<double>(), PredErrStart = new List<double>(), PredErrStop = new List<double>(),
                PressToCounter = new List<double>(), PressToCounterIdle = new List<double>(), PressToCounterBusy = new List<double>(), PressToServerStart = new List<double>(), PressToServerStartIdle = new List<double>(),
                CounterToServerStart = new List<double>(), StartMinusAck = new List<double>(), WindupComp = new List<double>(), WindupCompIdle = new List<double>(), WindupLatencyTicks = new List<double>(),
                PressToMoveVisible = new List<double>(), ServerCounterEcho = new List<double>(), BurstSizes = new List<double>(), StepsVsSpeed = new List<double>(), StopDecel = new List<double>(), ArriveFast = new List<double>();
            public List<int> PostToNextStart = new List<int>(); public int ZeroLctTicks, LctTicks, PressesLost, CounterNoServer;
            public Dictionary<string, int> CompByLatency = new Dictionary<string, int>();
            public List<string> FileNames = new List<string>();
        }

        static int Main(string[] args)
        {
            RetailBoot.Install(); Retail.Init();
            try { return Run(args); } catch (Exception ex) { Out.WriteLine(ex); return 2; }
        }

        static RetailCatalog cat410, cat409;
        static RetailCatalog CatFor(int version)
        {
            if (version == 409)
            {
                if (cat409 == null)
                {
                    try { cat409 = RetailCatalog.Load(RetailPaths.GameRoot, Path.Combine(FeelCommon.V409Dir(), "Gameplay.go.bin")); }
                    catch (IOException) { cat409 = RetailCatalog.Load(RetailPaths.GameRoot, Path.Combine(RetailPaths.GameRoot, @"Old\409\Gameplay.go.bin")); }
                }
                return cat409;
            }
            return cat410 ?? (cat410 = RetailCatalog.Load(RetailPaths.GameRoot));
        }

        static int Run(string[] args)
        {
            string retail = Arg(args, "--retail") ?? RetailPaths.Replays;
            string old409 = Arg(args, "--old409") ?? Path.Combine(RetailPaths.GameRoot, @"Old\409\ClientReplays");
            string priv = Arg(args, "--private") ?? @"D:\Vesper Private Training\verification\arena-native\mixed-test";
            int maxPrivate = int.Parse(Arg(args, "--maxPrivate") ?? "40");
            string exeDir = Path.GetDirectoryName(typeof(FeelProbe).Assembly.Location);
            string outPath = Arg(args, "--out") ?? Path.GetFullPath(Path.Combine(exeDir, @"..\Feel\reports\feel-probe.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));

            var jobs = new List<Tuple<string, string>>();
            foreach (var f in Directory.GetFiles(retail, "*.clientreplay").Where(f => new FileInfo(f).Length > 1000000).OrderBy(f => f))
            {
                int v = ReplayReader.ReadHeader(f).GameplayVersion;
                if (v == 410 || v == 409) jobs.Add(Tuple.Create("retail v" + v, f));
            }
            if (Directory.Exists(old409) && !args.Contains("--no-old"))
                foreach (var f in Directory.GetFiles(old409, "*.clientreplay").Where(f => new FileInfo(f).Length > 1000000).OrderBy(f => f))
                    if (!jobs.Any(j => Path.GetFileName(j.Item2) == Path.GetFileName(f)) && ReplayReader.ReadHeader(f).GameplayVersion == 409) jobs.Add(Tuple.Create("retail v409 (Old)", f));
            var runs = Arg(args, "--runs") != null ? Arg(args, "--runs").Split(',').ToList()
                : Directory.GetDirectories(priv).Where(d => HostHasAbilityPresses(Path.Combine(d, "host.txt")))
                    .OrderByDescending(d => new FileInfo(Path.Combine(d, "host.txt")).LastWriteTimeUtc).Take(maxPrivate).Select(Path.GetFileName)
                    .Concat(Directory.GetDirectories(priv).Where(d => PrivateLabel(d) == "private sim").Select(Path.GetFileName)).Distinct().ToList();
            foreach (var r in runs)
                foreach (var cd in Directory.GetDirectories(Path.Combine(priv, r), "client-*"))
                {
                    var rd = Path.Combine(cd, @"Battlerite\ClientReplays");
                    if (!Directory.Exists(rd)) continue;
                    foreach (var f in Directory.GetFiles(rd, "*.clientreplay").Where(f => new FileInfo(f).Length > 300000 && CanOpen(f))) jobs.Add(Tuple.Create(PrivateLabel(Path.Combine(priv, r)), f));
                }
            if (Arg(args, "--set") != null) { var want = Arg(args, "--set"); jobs = jobs.Where(j => j.Item1 == want).ToList(); }
            if (Arg(args, "--shard") != null) { var sp = Arg(args, "--shard").Split('/'); int k = int.Parse(sp[0]), m = int.Parse(sp[1]); jobs = jobs.Where((j, i) => i % m == k).ToList(); }
            if (args.Contains("--list")) { foreach (var j in jobs) Out.WriteLine(j.Item1 + "\t" + j.Item2); return 0; }
            int limit = int.Parse(Arg(args, "--limit") ?? "100000");
            var accs = new Dictionary<string, Acc>();
            var perFile = new List<Dictionary<string, object>>();
            foreach (var j in jobs.GroupBy(j => j.Item1).SelectMany(g => g.Take(limit)))
            {
                Acc a; if (!accs.TryGetValue(j.Item1, out a)) accs[j.Item1] = a = new Acc { Set = j.Item1 };
                try { var pf = Probe(j.Item2, a); pf["set"] = j.Item1; perFile.Add(pf); Out.WriteLine(j.Item1 + " " + Path.GetFileName(j.Item2) + " " + new JavaScriptSerializer().Serialize(pf)); }
                catch (Exception ex) { Out.WriteLine("FAIL " + j.Item2 + ": " + ex.GetBaseException().Message); }
            }
            var report = new Dictionary<string, object>();
            report["tool"] = "work/arena-native/dataserver/bin/FeelProbe.exe";
            report["generated"] = DateTime.Now.ToString("s");
            report["sets"] = accs.Values.ToDictionary(x => x.Set, Summ);
            report["files"] = perFile;
            File.WriteAllText(outPath, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(report));
            Out.WriteLine("wrote " + outPath);
            return 0;
        }

        /// <summary>"private sim" = DATAHOST_MODE=sim (MatchSim drives the match); "private legacy" = TeamArenaWorld (incl. mirror modes,
        /// which re-encode the legacy state).</summary>
        static string PrivateLabel(string runDir)
        {
            try
            {
                using (var s = new FileStream(Path.Combine(runDir, "host.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(s)) { var l = r.ReadLine() ?? ""; return l.Contains("mode Sim") ? "private sim" : "private legacy"; }
            }
            catch (IOException) { return "private legacy"; }
        }

        /// <summary>A recording still being written by a running client (another agent's match) is skipped.</summary>
        static bool CanOpen(string f)
        {
            try { using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read)) return true; } catch (IOException) { return false; }
        }

        static bool HostHasAbilityPresses(string hostTxt)
        {
            try
            {
                if (!File.Exists(hostTxt)) return false;
                using (var s = new FileStream(hostTxt, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(s)) { string l; while ((l = r.ReadLine()) != null) if (l.Contains("pressed=") && l.Contains("Ability")) return true; }
            }
            catch (IOException) { }
            return false;
        }

        static Dictionary<string, object> Summ(Acc a)
        {
            var d = new Dictionary<string, object>();
            d["files"] = a.Files; d["envelopes"] = a.Envelopes; d["inputFrames"] = a.Frames; d["serverCasts"] = a.Casts;
            Func<List<double>, object> D = xs => FeelCommon.Dist(xs);
            d["cadence"] = new Dictionary<string, object> {
                {"envelopeDeltaTick", FeelCommon.Hist(a.DTick, 1)}, {"envelopeDeltaMsPerTick", D(a.DMs)}, {"envelopeDeltaMsHist", FeelCommon.Hist(a.DMs, 1)},
                {"msMinusTickClock_driftMs", D(a.MsDrift)}, {"arrivalSpacingMs", D(a.Arrive)}, {"arrivalSpacingMs(client frames <12 ms around both)", D(a.ArriveFast)}, {"arrivalSpacingHist2ms(client frames <12 ms)", FeelCommon.Hist(a.ArriveFast, 2)}, {"arrivalSpacingHist2ms", FeelCommon.Hist(a.Arrive, 2)},
                {"arrivalJitterMs(oneWay, vs best)", D(a.ArriveJitter)}, {"burstSizes(envelopes within 3 ms)", FeelCommon.Hist(a.BurstSizes, 1)},
                {"clientFrameDtMs", D(a.FrameDt)}, {"inputFramesPerTick", FeelCommon.Hist(a.FramesPerTick, 1)} };
            d["clock"] = new Dictionary<string, object> {
                {"dLastCommandTimePerTickMs", D(a.DLct)}, {"dLctHist2ms", FeelCommon.Hist(a.DLct, 2)}, {"lctZeroTicks", a.ZeroLctTicks}, {"lctTicks", a.LctTicks},
                {"lctMinusNearestFrameEndMs", D(a.LctToFrameEnd)},
                {"loopLagMs(receiveStamp - LastCommandTime)", D(a.LoopLag)}, {"latencyFieldMs", D(a.LatencyField)},
                {"ackAgeMs(frameStart - stamp of acked tick)", D(a.AckAge)}, {"ticksBehind(newestReceived - ack at frame)", FeelCommon.Hist(a.AckBehind, 1)} };
            d["movement"] = new Dictionary<string, object> {
                {"stepResidualVsVelocityTimesdLct_m", D(a.ResCmd)}, {"stepResidualVsVelocityTimesdMs_m", D(a.ResMs)},
                {"clientRepredictionError_m(all non-cast walking ticks)", D(a.PredErr)}, {"clientRepredictionError_m(steady moving)", D(a.PredErrMoving)},
                {"clientRepredictionError_m(start ticks)", D(a.PredErrStart)}, {"clientRepredictionError_m(stop ticks)", D(a.PredErrStop)},
                {"stepLengthOverSpeedTimesDtTick", D(a.StepsVsSpeed)}, {"releaseDecel_ms2", D(a.StopDecel)},
                {"pressMoveToVisibleMotionMs", D(a.PressToMoveVisible)} };
            d["casts"] = new Dictionary<string, object> {
                {"pressToClientCounterMs(all)", D(a.PressToCounter)}, {"pressToClientCounterMs(idle)", D(a.PressToCounterIdle)}, {"pressToClientCounterMs(busy: server hero casting at press)", D(a.PressToCounterBusy)},
                {"pressToServerStartVisibleMs(all)", D(a.PressToServerStart)}, {"pressToServerStartVisibleMs(idle)", D(a.PressToServerStartIdle)},
                {"clientCounterToServerStartVisibleMs", D(a.CounterToServerStart)}, {"serverStartTickMinusClientAckTick", FeelCommon.Hist(a.StartMinusAck, 1)},
                {"serverEchoOfClientCounterMs(LastClientCastCounter)", D(a.ServerCounterEcho)},
                {"windupCompTicks(ceil30CT - T)", FeelCommon.Hist(a.WindupComp, 1)}, {"windupCompTicks(idle>=3)", FeelCommon.Hist(a.WindupCompIdle, 1)},
                {"windupCompByLoopLagTicks(idle>=3)", a.CompByLatency.OrderBy(k => k.Key).ToDictionary(k => k.Key, k => (object)k.Value)},
                {"postEndToNextServerStartTicks", FeelCommon.HistInt(a.PostToNextStart)}, {"pressesWithoutCounter", a.PressesLost}, {"countersWithoutServerStart", a.CounterNoServer} };
            d["recordings"] = a.FileNames;
            return d;
        }

        // ------------------------------------------------------------------ one recording
        struct HeroTick
        {
            public int Tick, Ms; public float Stamp; public bool HasPos; public Vector2 Pos, Vel; public float Lct, Latency, Speed, Friction; public int ClientCounter;
            public bool Casting, Post, AbilityCasting, Travelling, Controlled, Impaired, Dead; public int Ability; public bool Present;
        }

        static float F(EntityState e, string n, float def = float.NaN) { GameValue v; if (!e.TryGet(n, out v)) return def; try { return (float)v; } catch { return def; } }
        static bool B(EntityState e, string n) { GameValue v; if (!e.TryGet(n, out v)) return false; try { return (bool)v; } catch { return false; } }
        static int I(EntityState e, string n, int def = -1) { GameValue v; if (!e.TryGet(n, out v)) return def; try { return (int)v; } catch { return def; } }
        static Vector2 V(EntityState e, string n) { GameValue v; if (!e.TryGet(n, out v)) return new Vector2(); try { return (Vector2)v; } catch { return new Vector2(); } }
        static int TypeVal(EntityState e, string n)
        {
            GameValue v; if (!e.TryGet(n, out v)) return 0;
            try { return ((Gameplay.GameObjects.GameObjectTypeId)v).Id; } catch { try { return (int)v; } catch { return 0; } }
        }

        static Dictionary<string, object> Probe(string path, Acc a)
        {
            var schema = FeelCommon.SchemaFor(path);
            var hdr = ReplayReader.ReadHeader(path);
            var catalog = CatFor(hdr.GameplayVersion == 409 ? 409 : 410);
            var recs = FeelRecords.Read(path);
            var frames = recs.Where(r => r.Kind == 3).Select(r => FeelRecords.DecodeInput(r)).Where(f => f.Ok).ToList();
            var world = new ReplayWorld(path, schema);
            // Pass 1: all ticks, every character's state per tick (only characters: LastCommandTime + IsCasting fields).
            var ticks = new List<ReplayTick>(); var heroes = new Dictionary<int, List<HeroTick>>(); var localCount = new Dictionary<int, int>();
            var stampOfTick = new Dictionary<int, float>(); var wireCount = new Dictionary<string, int>();
            foreach (var t in world.Ticks())
            {
                ticks.Add(new ReplayTick { Number = t.Number, Ms = t.Ms, Timestamp = t.Timestamp });
                if (!stampOfTick.ContainsKey(t.Number)) stampOfTick[t.Number] = t.Timestamp;
                foreach (var e in t.Entries) if (e.Local) { var st = world.Entity(e.Index); if (st != null && st.Has("LastCommandTime") && st.Has("IsCasting")) localCount[e.Index] = (localCount.ContainsKey(e.Index) ? localCount[e.Index] : 0) + 1; }
                foreach (var e in t.Entries) { if (e.Schema == null || e.Present == null) continue; foreach (var fname in WireNames) { int sl = e.Schema.SlotOf(fname); if (sl >= 0 && e.Present[sl]) { var key = e.Index + ":" + fname; wireCount[key] = (wireCount.ContainsKey(key) ? wireCount[key] : 0) + 1; } } if (e.Schema.SlotOf("IsCasting") >= 0) { var key = e.Index + ":entries"; wireCount[key] = (wireCount.ContainsKey(key) ? wireCount[key] : 0) + 1; } }
                var present = new HashSet<int>(t.Entries.Select(e => e.Index));
                foreach (var e in world.Live)
                {
                    if (!e.Has("LastCommandTime") || !e.Has("IsCasting")) continue;
                    List<HeroTick> l; if (!heroes.TryGetValue(e.Index, out l)) heroes[e.Index] = l = new List<HeroTick>();
                    var p = e.Position;
                    l.Add(new HeroTick { Tick = t.Number, Ms = t.Ms, Stamp = t.Timestamp, HasPos = p.HasValue, Pos = p ?? new Vector2(), Vel = V(e, "Velocity"), Lct = F(e, "LastCommandTime"), Latency = F(e, "Latency"),
                        Speed = F(e, "MovementSpeed"), Friction = F(e, "Friction"), ClientCounter = I(e, "LastClientCastCounter"), Casting = B(e, "IsCasting"), Post = B(e, "IsPostCasting"),
                        AbilityCasting = B(e, "CastingAbilityIsCasting"), Travelling = B(e, "IsTravelling"), Controlled = B(e, "IsMovementControlled"), Impaired = B(e, "IsMovementImpaired"),
                        Dead = B(e, "IsDead"), Ability = TypeVal(e, "CastingAbilityType"), Present = present.Contains(e.Index) });
                }
            }
            a.Files++; a.FileNames.Add(path); a.Envelopes += ticks.Count; a.Frames += frames.Count;
            var pf = new Dictionary<string, object>(); pf["file"] = path; pf["version"] = hdr.GameplayVersion; pf["envelopes"] = ticks.Count; pf["frames"] = frames.Count;

            // ---- cadence (fighting part only: skip the first 300 ticks of opening)
            var wt = ticks.Where(t => t.Number > 320).ToList();
            double fitA = 0, fitB = 0; // ms = fitA + fitB*tick (least squares)
            if (wt.Count > 10)
            {
                double mx = wt.Average(t => (double)t.Number), my = wt.Average(t => (double)t.Ms);
                double sxy = wt.Sum(t => (t.Number - mx) * (t.Ms - my)), sxx = wt.Sum(t => (t.Number - mx) * (t.Number - mx));
                fitB = sxy / sxx; fitA = my - fitB * mx; pf["msPerTickFit"] = Math.Round(fitB, 4);
            }
            var oneWay = new List<double>();
            for (int i = 1; i < wt.Count; i++)
            {
                int dt = wt[i].Number - wt[i - 1].Number;
                if (dt <= 0) continue;
                a.DTick.Add(dt);
                if (dt == 1) a.DMs.Add(wt[i].Ms - wt[i - 1].Ms);
                a.MsDrift.Add(wt[i].Ms - (fitA + fitB * wt[i].Number));
                a.Arrive.Add((wt[i].Timestamp - wt[i - 1].Timestamp) * 1000.0);
                if (FastAround(frames, wt[i - 1].Timestamp, wt[i].Timestamp)) a.ArriveFast.Add((wt[i].Timestamp - wt[i - 1].Timestamp) * 1000.0);
                oneWay.Add(wt[i].Timestamp * 1000.0 - wt[i].Ms);
            }
            // one-way jitter vs the best (minimum) delay in a 10 s window
            for (int i = 0; i < oneWay.Count; i++) { int lo = Math.Max(0, i - 60), hi = Math.Min(oneWay.Count, i + 60); double m = double.MaxValue; for (int k = lo; k < hi; k++) m = Math.Min(m, oneWay[k]); a.ArriveJitter.Add(oneWay[i] - m); }
            for (int i = 0; i < wt.Count;) { int j = i + 1; while (j < wt.Count && (wt[j].Timestamp - wt[j - 1].Timestamp) < 0.003) j++; a.BurstSizes.Add(j - i); i = j; }
            foreach (var f in frames) a.FrameDt.Add(f.Duration * 1000.0);
            foreach (var g in frames.GroupBy(f => f.Ack)) a.FramesPerTick.Add(g.Count());
            // ack age: frame start - stamp at which the acked tick arrived; ticks behind newest received
            {
                int ti = 0; var sorted = ticks.OrderBy(t => t.Timestamp).ToList(); int newest = -1;
                foreach (var f in frames)
                {
                    while (ti < sorted.Count && sorted[ti].Timestamp <= f.Start + 1e-4) { newest = Math.Max(newest, sorted[ti].Number); ti++; }
                    float s; if (f.Ack > 320 && stampOfTick.TryGetValue(f.Ack, out s)) a.AckAge.Add((f.Start - s) * 1000.0);
                    if (f.Ack > 320 && newest >= 0) a.AckBehind.Add(newest - f.Ack);
                }
            }

            // ---- local hero
            int heroIndex = -1; string how = null;
            if (localCount.Count > 0) { heroIndex = localCount.OrderByDescending(k => k.Value).First().Key; how = "local entries"; }
            if (heroIndex < 0 || !heroes.ContainsKey(heroIndex))
            {
                // movement correlation: velocity direction vs the input direction of frames just before the tick's receive stamp
                double best = -2;
                foreach (var kv in heroes)
                {
                    double sum = 0; int n = 0; int fi = 0;
                    for (int hi = 1; hi < kv.Value.Count; hi++)
                    {
                        var h = kv.Value[hi]; var hp = kv.Value[hi - 1];
                        // velocity when the host sends it, else the per-tick position step (the legacy host never sends Velocity)
                        var vel = V2Len(h.Vel) >= 1 ? h.Vel : (h.HasPos && hp.HasPos && h.Tick == hp.Tick + 1 ? new Vector2((h.Pos.X - hp.Pos.X) * 30, (h.Pos.Y - hp.Pos.Y) * 30) : new Vector2());
                        if (V2Len(vel) < 1) continue;
                        while (fi < frames.Count - 1 && frames[fi + 1].Start < h.Stamp - 0.1f) fi++;
                        var f = frames.Count > 0 ? frames[fi] : null; if (f == null || V2Len(f.Move) < 0.5f) continue;
                        sum += (vel.X * f.Move.X + vel.Y * f.Move.Y) / (V2Len(vel) * V2Len(f.Move)); n++;
                    }
                    if (n > 50 && sum / n > best && sum / n > 0.5) { best = sum / n; heroIndex = kv.Key; how = "velocity/input correlation " + Math.Round(sum / n, 3) + " over " + n; }
                }
            }
            pf["hero"] = heroIndex; pf["heroBy"] = how;
            if (heroIndex < 0) return pf;
            var hero = heroes[heroIndex].Where(h => h.Tick > 320).ToList();
            var byTick = new Dictionary<int, HeroTick>(); foreach (var h in hero) byTick[h.Tick] = h;
            if (Environment.GetEnvironmentVariable("FEEL_DEBUG_HERO") != null)
                foreach (var h in hero.Skip(int.Parse(Environment.GetEnvironmentVariable("FEEL_DEBUG_HERO"))).Take(40))
                    Out.WriteLine("  hero t" + h.Tick + " ms" + h.Ms + " st" + h.Stamp.ToString("0.000") + " pos" + h.Pos + " has" + h.HasPos + " v" + h.Vel + " lct" + h.Lct + " lat" + h.Latency + " spd" + h.Speed + " fr" + h.Friction + " cc" + h.ClientCounter + " cast" + h.Casting + "/" + h.AbilityCasting + "/" + h.Post + " ab" + h.Ability + " dead" + h.Dead + " present" + h.Present);
            pf["heroTicksWithLct"] = hero.Count(h => !float.IsNaN(h.Lct) && h.Lct > 0);
            pf["heroWireFieldCounts"] = wireCount.Where(k => k.Key.StartsWith(heroIndex + ":")).ToDictionary(k => k.Key.Substring(k.Key.IndexOf(":") + 1), k => (object)k.Value);
            pf["heroTicksWithVelocity"] = hero.Count(h => h.Vel.X != 0 || h.Vel.Y != 0);

            // ---- clock
            var frameEnds = frames.Select(f => (double)f.End).ToArray();
            for (int i = 1; i < hero.Count; i++)
            {
                var h0 = hero[i - 1]; var h1 = hero[i];
                if (h1.Tick - h0.Tick != 1 || h1.Dead || float.IsNaN(h1.Lct) || float.IsNaN(h0.Lct) || h1.Lct <= 0 || h0.Lct <= 0) continue;
                a.LctTicks++;
                double d = (h1.Lct - h0.Lct) * 1000.0; if (Math.Abs(d) < 0.01) a.ZeroLctTicks++;
                a.DLct.Add(d);
                if (d > 0.01) a.LoopLag.Add((h1.Stamp - h1.Lct) * 1000.0);
                if (!float.IsNaN(h1.Latency) && h1.Latency > 0) a.LatencyField.Add(h1.Latency * 1000.0);
                if (frameEnds.Length > 0 && d > 0.01)
                {
                    int k = Array.BinarySearch(frameEnds, (double)h1.Lct); if (k < 0) k = ~k;
                    double bestd = double.MaxValue; for (int q = Math.Max(0, k - 1); q <= Math.Min(frameEnds.Length - 1, k); q++) if (Math.Abs(frameEnds[q] - h1.Lct) < Math.Abs(bestd)) bestd = frameEnds[q] - h1.Lct;
                    a.LctToFrameEnd.Add(-bestd * 1000.0);
                }
            }

            // ---- movement: step residuals and client re-prediction
            int pe = 0;
            for (int i = 1; i < hero.Count; i++)
            {
                var h0 = hero[i - 1]; var h1 = hero[i];
                if (h1.Tick - h0.Tick != 1 || !h0.HasPos || !h1.HasPos || h1.Dead || h1.Travelling || h1.Controlled || h0.Travelling || h0.Controlled) continue;
                var step = new Vector2(h1.Pos.X - h0.Pos.X, h1.Pos.Y - h0.Pos.Y);
                bool steady = V2Len(h1.Vel) > 0.5f && V2Len(new Vector2(h1.Vel.X - h0.Vel.X, h1.Vel.Y - h0.Vel.Y)) < 0.02f;
                float dl = h1.Lct - h0.Lct, dm = (h1.Ms - h0.Ms) / 1000f;
                if (steady && !float.IsNaN(dl))
                {
                    a.ResCmd.Add(V2Len(new Vector2(step.X - h1.Vel.X * dl, step.Y - h1.Vel.Y * dl)));
                    a.ResMs.Add(V2Len(new Vector2(step.X - h1.Vel.X * dm, step.Y - h1.Vel.Y * dm)));
                    if (!h1.Casting && h1.Speed > 0) a.StepsVsSpeed.Add(V2Len(step) / (h1.Speed / 30f));
                }
                // stop deceleration (velocity magnitude drop per dLct when input released)
                if (V2Len(h0.Vel) > 1 && V2Len(h1.Vel) < V2Len(h0.Vel) - 0.05f && dl > 0.005f && !h1.Casting) a.StopDecel.Add((V2Len(h0.Vel) - V2Len(h1.Vel)) / dl);
                // re-prediction: frames with End in (Lct0, Lct1]
                if (h1.Casting || h0.Casting || h1.Post || h0.Post || float.IsNaN(dl) || dl <= 0.005f || h1.Speed <= 0) continue;
                while (pe < frames.Count && frames[pe].End <= h0.Lct + 0.0005f) pe++;
                var walk = new DataHost.Feel.WalkModel { Position = h0.Pos, Velocity = V2Len(h0.Vel) > 0.01f || i < 2 || hero[i - 2].Tick != h0.Tick - 1 || !hero[i - 2].HasPos ? h0.Vel : new Vector2((h0.Pos.X - hero[i - 2].Pos.X) * 30f, (h0.Pos.Y - hero[i - 2].Pos.Y) * 30f), Speed = h1.Speed, Friction = float.IsNaN(h1.Friction) || h1.Friction <= 0 ? 30 : h1.Friction };
                int q2 = pe, used = 0; bool anyMove = false, anyIdle = false;
                while (q2 < frames.Count && frames[q2].End <= h1.Lct + 0.0005f)
                {
                    var f = frames[q2++]; bool mv = V2Len(f.Move) > 0.01f;
                    if (mv) anyMove = true; else anyIdle = true;
                    walk.Step(mv ? f.Move : new Vector2(), f.Duration); used++;
                }
                if (used == 0) continue;
                double err = V2Len(new Vector2(walk.Position.X - h1.Pos.X, walk.Position.Y - h1.Pos.Y));
                a.PredErr.Add(err);
                if (anyMove && !anyIdle && V0(hero, i) > 0.9 * h1.Speed) a.PredErrMoving.Add(err);
                if (anyMove && V0(hero, i) < 0.3) a.PredErrStart.Add(err);
                if (anyIdle && !anyMove && V0(hero, i) > 1) a.PredErrStop.Add(err);
            }
            // press move (Move flag rising) -> first receive stamp showing |Velocity|>0.5 from rest
            {
                int ti = 0;
                for (int i = 1; i < frames.Count; i++)
                {
                    bool m0 = V2Len(frames[i - 1].Move) > 0.01f, m1 = V2Len(frames[i].Move) > 0.01f;
                    if (!m1 || m0) continue;
                    float tp = frames[i].Start;
                    while (ti < hero.Count && hero[ti].Stamp < tp) ti++;
                    if (ti >= hero.Count || V2Len(hero[Math.Max(0, ti - 1)].Vel) > 0.3f || hero[ti].Casting) continue;
                    for (int k = ti; k < hero.Count && hero[k].Stamp < tp + 0.6f; k++) if (V2Len(hero[k].Vel) > 0.5f) { a.PressToMoveVisible.Add((hero[k].Stamp - tp) * 1000.0); break; }
                }
            }

            // ---- casts
            var casts = new List<int[]>(); // start tick (first IsCasting), release tick, post end tick, ability id
            for (int i = 1; i < hero.Count; i++)
            {
                var h0 = hero[i - 1]; var h1 = hero[i];
                bool newCast = h1.Casting && (!h0.Casting || (h0.Post && !h1.Post && h1.AbilityCasting) || (h0.Ability != h1.Ability && h1.Ability != 0));
                if (!newCast) continue;
                int rel = -1, post = -1;
                for (int k = i + 1; k < hero.Count && hero[k].Tick < h1.Tick + 200; k++)
                {
                    if (rel < 0 && hero[k].Post && !hero[k].AbilityCasting) rel = hero[k].Tick;
                    if (rel < 0 && !hero[k].Casting) break;   // interrupted
                    if (rel >= 0 && !hero[k].Post) { post = hero[k].Tick; break; }
                }
                casts.Add(new[] { h1.Tick, h1.AbilityCasting ? rel : -1, post, h1.Ability, i });
            }
            a.Casts += casts.Count;
            int prevPostEnd = int.MinValue;
            foreach (var c in casts.OrderBy(c => c[0]))
            {
                if (prevPostEnd != int.MinValue && c[0] - prevPostEnd >= 0 && c[0] - prevPostEnd < 30) a.PostToNextStart.Add(c[0] - prevPostEnd);
                if (c[2] > 0) prevPostEnd = c[2];
                if (c[1] < 0) continue;
                RetailType at = null;
                if (!catalog.TryGet(c[3], out at)) { var s = schema.ByTypeIndex(c[3]); if (s != null) catalog.TryGet(s.TypeId, out at); }
                if (at == null || !at.Is("Ability")) continue;
                double ct = at.Float("CastTime", 1); if (ct <= 0.15) continue;
                int T = c[1] - (c[0] - 1); int comp = (int)Math.Ceiling(Math.Round(30 * ct, 6)) - T;
                a.WindupComp.Add(comp);
                // idle before start
                int idx = c[4]; int g = 0; for (int k = idx - 1; k >= 0 && !hero[k].Casting && g < 10; k--) g++;
                if (g >= 3)
                {
                    a.WindupCompIdle.Add(comp);
                    var h = hero[idx];
                    // loop lag at start (ms -> ticks)
                    var lagNear = hero.Skip(Math.Max(0, idx - 15)).Take(15).Where(x => x.Lct > 0).Select(x => (x.Stamp - x.Lct) * 1000.0).ToList();
                    if (lagNear.Count > 0)
                    {
                        double lag = FeelCommon.Pct(lagNear, 0.5); string key = "loopLag " + (Math.Floor(lag / 33.33)).ToString("0") + "-" + (Math.Floor(lag / 33.33) + 1).ToString("0") + " ticks: comp " + comp;
                        a.CompByLatency[key] = (a.CompByLatency.ContainsKey(key) ? a.CompByLatency[key] : 0) + 1;
                        a.WindupLatencyTicks.Add(lag / 33.33);
                    }
                }
            }
            // press edges (ability flags) -> client counter -> server start
            const InputFlags abil = InputFlags.Ability1 | InputFlags.Ability2 | InputFlags.Ability3 | InputFlags.Ability4 | InputFlags.Ability5 | InputFlags.Ability6 | InputFlags.Ability7 | InputFlags.Ability8 |
                                   InputFlags.EXAbility1 | InputFlags.EXAbility2 | InputFlags.EXAbility3;
            int counterIdx = CounterSlot(frames);
            var counterRises = new List<InputFrame>();
            for (int i = 1; i < frames.Count; i++) if (counterIdx >= 0 && frames[i].Ints.Length > counterIdx && frames[i].Ints[counterIdx] != frames[i - 1].Ints[counterIdx]) counterRises.Add(frames[i]);
            pf["clientCounterSlot"] = counterIdx; pf["clientCounterChanges"] = counterRises.Count; pf["serverCasts"] = casts.Count;
            var startStamps = casts.Select(c => new { Tick = c[0], Stamp = byTick.ContainsKey(c[0]) ? byTick[c[0]].Stamp : float.NaN }).Where(x => !float.IsNaN(x.Stamp)).ToList();
            int ci = 0, si = 0;
            for (int i = 1; i < frames.Count; i++)
            {
                var down = frames[i].Flags & ~frames[i - 1].Flags & abil; if (down == 0) continue;
                float tp = frames[i].Start;
                // server state at press: casting?
                bool busy = false; foreach (var h in hero) { if (h.Stamp > tp) break; busy = h.Casting; }
                while (ci < counterRises.Count && counterRises[ci].Start < tp - 1e-4) ci++;
                InputFrame cr = ci < counterRises.Count && counterRises[ci].Start - tp < 1.5f ? counterRises[ci] : null;
                // skip if another press happens before this counter change (ambiguous)
                bool ambiguous = false; if (cr != null) for (int k = i + 1; k < frames.Count && frames[k].Start < cr.Start; k++) if ((frames[k].Flags & ~frames[k - 1].Flags & abil) != 0) { ambiguous = true; break; }
                while (si < startStamps.Count && startStamps[si].Stamp < tp) si++;
                var ss = si < startStamps.Count && startStamps[si].Stamp - tp < 1.5f ? startStamps[si] : null;
                if (cr == null) { a.PressesLost++; }
                else if (!ambiguous)
                {
                    double d = (cr.Start - tp) * 1000.0; a.PressToCounter.Add(d); (busy ? a.PressToCounterBusy : a.PressToCounterIdle).Add(d);
                    if (!(ss != null && ss.Stamp >= cr.Start && ss.Stamp - cr.Start < 0.4f)) a.CounterNoServer++;
                    // server echo of the counter (LastClientCastCounter, LocalUser)
                    int want = cr.Ints[counterIdx];
                    foreach (var h in hero) if (h.Stamp >= cr.Start && h.ClientCounter == want) { if (h.Stamp - cr.Start < 1.5f) a.ServerCounterEcho.Add((h.Stamp - cr.Start) * 1000.0); break; }
                }
            }
            // cast-driven matching: every server cast start -> latest counter change in the 400 ms before its receive stamp -> latest press
            // edge in the 600 ms before that counter change.
            var presses = new List<InputFrame>(); for (int i = 1; i < frames.Count; i++) if ((frames[i].Flags & ~frames[i - 1].Flags & abil) != 0) presses.Add(frames[i]);
            int matched = 0;
            foreach (var ss in startStamps)
            {
                var cr = counterRises.LastOrDefault(x => x.Start <= ss.Stamp && ss.Stamp - x.Start < 0.4f);
                float anchor = cr != null ? cr.Start : ss.Stamp;
                var pr = presses.LastOrDefault(x => x.Start <= anchor + 1e-4 && anchor - x.Start < 0.6f);
                if (cr != null) { a.CounterToServerStart.Add((ss.Stamp - cr.Start) * 1000.0); a.StartMinusAck.Add(ss.Tick - cr.Ack); }
                if (pr != null)
                {
                    matched++;
                    bool busy = false; foreach (var h in hero) { if (h.Stamp > pr.Start) break; busy = h.Casting; }
                    a.PressToServerStart.Add((ss.Stamp - pr.Start) * 1000.0); if (!busy) a.PressToServerStartIdle.Add((ss.Stamp - pr.Start) * 1000.0);
                }
            }
            pf["serverStartsMatchedToPress"] = matched;
            return pf;
        }

        /// <summary>The Xd int that increments once per client-side cast (the client cast counter): the slot with the most small
        /// positive increments.</summary>
        static int CounterSlot(List<InputFrame> frames)
        {
            if (frames.Count < 2) return -1;
            int n = frames.Max(f => f.Ints.Length); int best = -1, bestInc = 0;
            for (int s = 0; s < n; s++)
            {
                int inc = 0; for (int i = 1; i < frames.Count; i++) if (frames[i].Ints.Length > s && frames[i - 1].Ints.Length > s) { int d = frames[i].Ints[s] - frames[i - 1].Ints[s]; if (d == 1) inc++; }
                if (inc > bestInc) { bestInc = inc; best = s; }
            }
            return best;
        }

        /// <summary>Every client input frame overlapping [t0 - 15 ms, t1] lasted under 12 ms: receive stamps are taken once per client
        /// frame, so only then does the stamp spacing show the server send spacing rather than the client's own frame pacing.</summary>
        static bool FastAround(List<InputFrame> frames, float t0, float t1)
        {
            int lo = 0, hi = frames.Count - 1;
            while (lo < hi) { int mid = (lo + hi) / 2; if (frames[mid].End < t0 - 0.015f) lo = mid + 1; else hi = mid; }
            bool any = false;
            for (int i = lo; i < frames.Count && frames[i].Start <= t1; i++) { any = true; if (frames[i].Duration >= 0.012f) return false; }
            return any;
        }

        /// <summary>Speed at tick i-1: synced Velocity, else the previous per-tick step (legacy host sends no Velocity).</summary>
        static float V0(List<HeroTick> hero, int i)
        {
            var h0 = hero[i - 1]; if (V2Len(h0.Vel) > 0.01f || i < 2) return V2Len(h0.Vel);
            var hp = hero[i - 2]; if (hp.Tick != h0.Tick - 1 || !hp.HasPos || !h0.HasPos) return 0;
            return V2Len(new Vector2(h0.Pos.X - hp.Pos.X, h0.Pos.Y - hp.Pos.Y)) * 30f;
        }

        static readonly string[] WireNames = { "Velocity", "LastCommandTime", "Latency", "InputDirection", "Friction", "Acceleration", "MovementSpeed", "LastClientCastCounter", "IsCasting" };
        static float V2Len(Vector2 v) { return (float)Math.Sqrt(v.X * v.X + v.Y * v.Y); }
    }

    /// <summary>Client-side walking used for re-prediction: the dataserver Locomotion default (AccelerateThenFriction, Acceleration 150),
    /// no collision. Copied (not referenced) so the tool needs no Movement build.</summary>
    public sealed class WalkModel
    {
        public Vector2 Position, Velocity; public float Speed = 3.75f, Accel = 150f, Friction = 30f;
        public void Step(Vector2 input, float dt)
        {
            if (dt <= 0) return;
            float il = (float)Math.Sqrt(input.X * input.X + input.Y * input.Y);
            var v = new Vector2(Velocity.X + input.X * Accel * dt, Velocity.Y + input.Y * Accel * dt);
            float l = (float)Math.Sqrt(v.X * v.X + v.Y * v.Y), drop = Friction * dt;
            v = l <= drop || l == 0 ? new Vector2() : new Vector2(v.X * (l - drop) / l, v.Y * (l - drop) / l);
            l = (float)Math.Sqrt(v.X * v.X + v.Y * v.Y); float max = Speed * Math.Min(1f, il > 0 ? il : 1f);
            if (l > max && l > 0) v = new Vector2(v.X * max / l, v.Y * max / l);
            Velocity = v; Position = new Vector2(Position.X + v.X * dt, Position.Y + v.Y * dt);
        }
    }
}
