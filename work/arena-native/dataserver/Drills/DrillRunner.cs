// DrillRunner.exe [gameRoot|-] [--champions a,b] [--max N] [--filter text] [--out dir] [--no-wire]
// Runs every drill scenario of DataHost.Drills.DrillMatrix in isolation through DataHost.Sim.MatchSim (fresh sim per scenario, one caster
// with inputs, TutorialDummy targets that never act), compares the observation with the data-derived expectations, decodes every
// snapshot the sim builds with the retail codec (EntityCodec), and writes
//   outputs/Data host - drills.json, outputs/Data host - drills.md, outputs/Data host - live drill plan.json.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Components;
using DataHost.Drills;
using DataHost.Kits;
using DataHost.Sim;
using Gameplay;
using MathCore;
using StunNetwork;

static class DrillRunner
{
    static TextWriter Out;

    static int Main(string[] args)
    {
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        System.Threading.Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        string root = args.Length > 0 && !args[0].StartsWith("--") && args[0] != "-" ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        RetailPaths.GameRoot = root;
        RetailBoot.Install();
        RetailRuntime.Install(root);
        try { return Run(root, args); }
        catch (Exception e) { Out.WriteLine("FATAL " + e); return 2; }
    }

    static string Arg(string[] a, string n, string d = null) { for (int i = 0; i < a.Length - 1; i++) if (a[i] == n) return a[i + 1]; return d; }

    sealed class Counter : SortedDictionary<string, int>
    {
        public Counter() : base(StringComparer.Ordinal) { }
        public void Inc(string k, int n = 1) { int v; TryGetValue(k, out v); this[k] = v + n; }
    }

    // ================================================================== observation
    sealed class Obs
    {
        public readonly List<SimEvent> Events = new List<SimEvent>();
        public int RemovalPayloads;
        public Vector2 Enemy0, EnemyEnd, Caster0, CasterEnd, CasterAtPress; public double CasterEnergyEnd, EnemyHealth0, EnemyHealthEnd, AllyHealth0, AllyHealthEnd, MaxShieldEnemy, MaxShieldAlly, MaxShieldCaster; public int ShieldTickEnemy = -1, ShieldTickAlly = -1;
        public int KbMoveFirst = -1, KbMoveLast = -1;
        public int Snapshots, Entries, EntriesOk, EntriesFail; public List<string> WireErrors = new List<string>();
        public string Error; public SortedDictionary<string, int> Gaps;
    }

    sealed class CheckResult
    {
        public string Check, Seat, Status, Expected, Observed, Rule, Owner; public int Tick = -1;
    }

    static int Run(string root, string[] args)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        string outDir = Arg(args, "--out", Path.Combine(repo, "outputs"));
        bool wire = !args.Contains("--no-wire");
        int max = int.Parse(Arg(args, "--max", "1000000"));
        string filter = Arg(args, "--filter");
        var onlyChamps = Arg(args, "--champions") == null ? null : new HashSet<string>(Arg(args, "--champions").Split(','), StringComparer.OrdinalIgnoreCase);

        var cat = RetailCatalog.Load(root);
        // spawn gates are open during rounds (MatchGate rule): switch off every SpawnBlock polygon of the arena
        var probeMap = new MapGeometry(root, "37bc7bd5353c26b4e93cb844b3c67c12");
        var grid = new List<Vector2>(); for (int gx = -40; gx <= 40; gx++) for (int gy = -30; gy <= 30; gy++) grid.Add(new Vector2(gx * 0.5f, gy * 0.5f));
        var gates = probeMap.PolygonsContaining(grid, MapGeometry.SpawnBlock).ToList();
        var data = new SimData(new SimConfig { GameRoot = root, DisabledGeometry = gates }, cat);
        Out.WriteLine("spawn gates disabled: " + string.Join(",", gates));
        Out.WriteLine("sim data ready (" + clock.ElapsedMilliseconds / 1000 + " s); kits: " + string.Join(", ", data.Kits.Select(k => k.Key + "=" + k.Value)));
        var mx = new DrillMatrix(cat, data.Buffs, data.Rites, data.Map);
        // kit script ownership (KitRegistry: type -> script; assembly -> Kits/<Champion>)
        foreach (var kv in KitRegistry.All)
        {
            var an = kv.Value.GetType().Assembly.GetName().Name;
            string owner = an == "DataHost.Kits" ? "Kits/Ashka" : an.StartsWith("DataHost.Kits.") ? "Kits/" + an.Substring("DataHost.Kits.".Length) : an;
            mx.ScriptOwner[kv.Key] = owner;
        }
        // champions and evidence from the roster readiness report and kit gate reports
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 512 };
        var champs = new List<KeyValuePair<string, int>>();
        var evidence = new Dictionary<string, bool>(StringComparer.Ordinal);      // champion|object -> v410 evidence
        var evidenceSrc = new Dictionary<string, string>(StringComparer.Ordinal);
        string rosterPath = Path.Combine(repo, "outputs", "Battlerite - roster readiness.json");
        if (File.Exists(rosterPath))
        {
            var rr = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(rosterPath));
            foreach (Dictionary<string, object> c in (System.Collections.ArrayList)rr["champions"])
            {
                string name = (string)c["champion"]; int id = Convert.ToInt32(c["id"]);
                champs.Add(new KeyValuePair<string, int>(name, id));
                foreach (Dictionary<string, object> o in (System.Collections.ArrayList)c["objects"])
                {
                    bool ev = o.ContainsKey("v410Evidence") && o["v410Evidence"] is bool && (bool)o["v410Evidence"];
                    string k = name + "|" + (string)o["name"]; if (ev) { evidence[k] = true; evidenceSrc[k] = "roster readiness (v410 releases / rite equipped)"; } else if (!evidence.ContainsKey(k)) evidence[k] = false;
                }
            }
        }
        foreach (var f in Directory.GetFiles(Path.Combine(repo, "outputs"), "Data host - * kit gate.json"))
        {
            string champ = Path.GetFileName(f).Substring("Data host - ".Length).Replace(" kit gate.json", "");
            try
            {
                var g = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(f));
                if (!g.ContainsKey("kitTable")) continue;
                foreach (Dictionary<string, object> row in (System.Collections.ArrayList)g["kitTable"])
                {
                    int n = row.ContainsKey("checks") && row["checks"] != null ? Convert.ToInt32(row["checks"]) : 0;
                    string k = champ + "|" + (string)row["object"];
                    if (n > 0) { evidence[k] = true; evidenceSrc[k] = "kit gate (" + n + " replay checks)"; } else if (!evidence.ContainsKey(k)) evidence[k] = false;
                }
            }
            catch (Exception e) { Out.WriteLine("kit gate unreadable " + f + ": " + e.Message); }
        }
        if (champs.Count == 0) champs.AddRange(new[] { "Alysia:613085868", "Ashka:1", "Bakko:1422481252", "Blossom:543520739", "Croak:1208445212", "Destiny:870711570", "Ezmo:1377055301", "Freya:1606711539", "Iva:842211418", "Jade:65687534", "Jamila:1661996559", "Jumong:39373466", "Lucie:467463015", "Oldur:1908945514", "Pearl:44962063", "Pestilus:1649551456", "Poloma:1134478706", "Raigon:1749055646", "Rook:1318732017", "Ruh Kaan:550061327", "Shen Rao:2139904082", "Shifu:763360732", "Sirius:259914044", "Taya:154382530", "Thorn:1463164578", "Ulric:1455985392", "Varesh:369797039", "Zander:1496688063" }.Select(x => new KeyValuePair<string, int>(x.Split(':')[0], int.Parse(x.Split(':')[1]))));
        if (onlyChamps != null) champs = champs.Where(c => onlyChamps.Contains(c.Key)).ToList();
        mx.Generate(champs, null);
        foreach (var l in mx.Log) Out.WriteLine(l);
        var scen = mx.Scenarios.Where(s => filter == null || s.Id.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).Take(max).ToList();
        Out.WriteLine("matrix: " + mx.Scenarios.Count + " scenarios, running " + scen.Count + " (" + clock.ElapsedMilliseconds / 1000 + " s)");

        // ---------------------------------------------------------------- run
        var results = new List<Dictionary<string, object>>();
        var perChamp = new SortedDictionary<string, int[]>(StringComparer.Ordinal);           // pass, fail, unknown, scenarios
        var perItem = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        var itemMeta = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var classes = new Counter(); var classExamples = new Dictionary<string, List<string>>();
        var firstClasses = new Counter(); var firstExamples = new Dictionary<string, List<string>>();
        var checkTotals = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        var gaps = new Counter();
        int wireSnaps = 0, wireEnt = 0, wireOk = 0, wireFail = 0; var wireErrors = new List<string>();
        var codec = wire ? new EntityCodec(NetworkSchema.Default) : null;
        int done = 0;
        foreach (var s in scen)
        {
            var obs = RunOne(data, s, codec);
            if (obs.Gaps != null) foreach (var g in obs.Gaps) gaps.Inc(Regex(g.Key), g.Value);
            wireSnaps += obs.Snapshots; wireEnt += obs.Entries; wireOk += obs.EntriesOk; wireFail += obs.EntriesFail; foreach (var e in obs.WireErrors) if (wireErrors.Count < 30) wireErrors.Add(s.Id + ": " + e);
            var checks = Evaluate(s, obs);
            if (wire) checks.Add(new CheckResult { Check = "wire.decode", Status = obs.EntriesFail == 0 && obs.Error == null ? "pass" : "fail", Expected = "all entries decode", Observed = obs.EntriesOk + "/" + obs.Entries + (obs.WireErrors.Count > 0 ? " " + obs.WireErrors[0] : ""), Owner = "Runtime/Net (snapshot)", Rule = "EntityCodec decode of World.BuildSnapshot" });
            if (obs.Error != null) checks.Insert(0, new CheckResult { Check = "run", Status = "fail", Expected = "no exception", Observed = obs.Error, Owner = s.KitOwner ?? "Sim" });
            string status = checks.Any(c => c.Status == "fail") ? "fail" : checks.Any(c => c.Status == "pass" && c.Check != "wire.decode") ? "pass" : "unknown";
            int[] pc; if (!perChamp.TryGetValue(s.Champion, out pc)) perChamp[s.Champion] = pc = new int[4];
            pc[status == "pass" ? 0 : status == "fail" ? 1 : 2]++; pc[3]++;
            int[] pi; if (!perItem.TryGetValue(s.ItemKey, out pi)) { perItem[s.ItemKey] = pi = new int[4]; }
            pi[status == "pass" ? 0 : status == "fail" ? 1 : 2]++; pi[3]++;
            if (!itemMeta.ContainsKey(s.ItemKey))
            {
                string[] names = s.Rite != null ? new[] { s.Rite } : new[] { s.Ability, s.CastObject };
                bool ev = names.Any(n => n != null && evidence.ContainsKey(s.Champion + "|" + n) && evidence[s.Champion + "|" + n]);
                string src = names.Where(n => n != null && evidenceSrc.ContainsKey(s.Champion + "|" + n)).Select(n => evidenceSrc[s.Champion + "|" + n]).FirstOrDefault();
                itemMeta[s.ItemKey] = new[] { s.Champion, s.Rite ?? s.Ability, s.Group, ev ? "replay" : "drill-only", src ?? "", s.Family, s.KitOwner ?? "" };
            }
            foreach (var c in checks)
            {
                string kind = c.Check.Contains(":") ? c.Check.Substring(0, c.Check.IndexOf(':')) : c.Check;
                int[] ct; if (!checkTotals.TryGetValue(kind, out ct)) checkTotals[kind] = ct = new int[3];
                ct[c.Status == "pass" ? 0 : c.Status == "fail" ? 1 : 2]++;
                if (c.Status == "fail")
                {
                    string cls = kind + " | " + c.Owner;
                    classes.Inc(cls);
                    List<string> ex; if (!classExamples.TryGetValue(cls, out ex)) classExamples[cls] = ex = new List<string>();
                    if (ex.Count < 6) ex.Add(s.Id + ": expected " + c.Expected + ", observed " + c.Observed);
                }
            }
            var first = checks.Where(c => c.Status == "fail").OrderBy(c => c.Tick < 0 ? int.MaxValue : c.Tick).FirstOrDefault();
            if (first != null) { string fk = (first.Check.Contains(":") ? first.Check.Substring(0, first.Check.IndexOf(':')) : first.Check) + " | " + first.Owner; firstClasses.Inc(fk); List<string> fe; if (!firstExamples.TryGetValue(fk, out fe)) firstExamples[fk] = fe = new List<string>(); if (fe.Count < 8) fe.Add(s.Id); }
            var row = new Dictionary<string, object> {
                { "id", s.Id }, { "champion", s.Champion }, { "slot", s.Slot }, { "ex", s.Ex }, { "variant", s.Variant }, { "ability", s.Ability }, { "rite", s.Rite }, { "riteClass", s.RiteClass },
                { "family", s.Family }, { "castObject", s.CastObject }, { "kitScript", s.KitOwner }, { "target", s.Target.ToString() }, { "distance", Math.Round(s.Distance, 3) },
                { "preconditions", s.Pre.Select(p => p.ToString()).ToList() }, { "presses", s.Presses.Select(p => "t" + p.Tick + " slot" + p.Slot + (p.Ex ? "EX" : "") + " (" + p.Why + ")").ToList() }, { "ticks", s.Ticks },
                { "status", status }, { "evidence", itemMeta[s.ItemKey][3] }, { "corrections", s.Corrections },
                { "firstDivergence", first == null ? null : first.Check + (first.Seat != null ? "@" + first.Seat : "") + ": expected " + first.Expected + ", observed " + first.Observed + (first.Tick >= 0 ? " (t" + first.Tick + ")" : "") + " [" + first.Owner + "]" },
                { "checks", checks.Select(c => new Dictionary<string, object> { { "check", c.Check }, { "seat", c.Seat }, { "status", c.Status }, { "expected", c.Expected }, { "observed", c.Observed }, { "owner", c.Owner }, { "rule", c.Rule } }).ToList() } };
            if (status == "fail") row["events"] = obs.Events.Take(40).Select(e => e.ToString() + (e.Category != null ? " [" + e.Category + "]" : "")).ToList();
            results.Add(row);
            if (++done % 200 == 0) Out.WriteLine("  " + done + "/" + scen.Count + " (" + clock.ElapsedMilliseconds / 1000 + " s)");
        }
        int P = results.Count(r => (string)r["status"] == "pass"), F = results.Count(r => (string)r["status"] == "fail"), U = results.Count(r => (string)r["status"] == "unknown");
        Out.WriteLine("drills: " + results.Count + " pass " + P + " fail " + F + " unknown " + U + "; wire " + wireOk + "/" + wireEnt + " entries over " + wireSnaps + " snapshots (" + clock.ElapsedMilliseconds / 1000 + " s)");

        // ---------------------------------------------------------------- live drill plan
        var plan = LivePlan(mx, scen);

        // ---------------------------------------------------------------- report
        var report = new Dictionary<string, object>();
        report["scope"] = "Isolated per-ability drills (dataserver/Drills). Every champion of the roster (retail catalog), every ability slot with chain links, EX, ultimate, recast and charged variants, and every battlerite as a variant of the ability it modifies, cast by one champion at a fixed open map site facing +X against TutorialDummy targets that never act (enemy at in-range center / range edge / out of range / behind a wall, ally for heals and shields, self for self buffs and dashes), with preconditions (energy = cost, cost-1 rejection, Rage, charged, target buffs the cast object references). Each scenario runs in a fresh DataHost.Sim.MatchSim; outcomes are compared with expectations derived from retail constants (RiteLoadout.Effective for battlerites) and the measured rules of specs/*.md, never from the sim. 'unknown' expectations record the observation only. Every snapshot is decoded back with EntityCodec.";
        report["generated"] = DateTime.Now.ToString("s");
        report["clock"] = "34 ms per tick (world clock), press on tick " + DrillMatrix.PressTick + " after a 5-tick idle start";
        report["site"] = mx.Log.FirstOrDefault(l => l.StartsWith("site"));
        report["dummy"] = "TutorialDummy (" + DrillMatrix.DummyType + "), SpellCollisionRadius " + mx.DummyRadius;
        report["kits"] = data.Kits;
        report["totals"] = new Dictionary<string, object> { { "scenarios", results.Count }, { "matrixSize", mx.Scenarios.Count }, { "pass", P }, { "fail", F }, { "unknown", U },
            { "checks", checkTotals.ToDictionary(k => k.Key, k => (object)new Dictionary<string, int> { { "pass", k.Value[0] }, { "fail", k.Value[1] }, { "unknown", k.Value[2] } }) },
            { "wire", new Dictionary<string, object> { { "snapshots", wireSnaps }, { "entries", wireEnt }, { "decodedOk", wireOk }, { "failed", wireFail }, { "errors", wireErrors } } } };
        report["perChampion"] = perChamp.ToDictionary(k => k.Key, k => (object)new Dictionary<string, int> { { "scenarios", k.Value[3] }, { "pass", k.Value[0] }, { "fail", k.Value[1] }, { "unknown", k.Value[2] } });
        report["firstDivergenceClasses"] = firstClasses.OrderByDescending(x => x.Value).Select(x => new Dictionary<string, object> { { "class", x.Key }, { "scenarios", x.Value }, { "examples", firstExamples[x.Key] } }).ToList();
        report["failureClasses"] = classes.OrderByDescending(x => x.Value).Select(x => new Dictionary<string, object> { { "class", x.Key }, { "checks", x.Value }, { "examples", classExamples[x.Key] } }).ToList();
        report["coverage"] = perItem.Select(k => new Dictionary<string, object> { { "champion", itemMeta[k.Key][0] }, { "item", itemMeta[k.Key][1] }, { "group", itemMeta[k.Key][2] }, { "evidence", itemMeta[k.Key][3] }, { "evidenceSource", itemMeta[k.Key][4] }, { "family", itemMeta[k.Key][5] }, { "kitScript", itemMeta[k.Key][6] },
            { "scenarios", k.Value[3] }, { "pass", k.Value[0] }, { "fail", k.Value[1] }, { "unknown", k.Value[2] } }).ToList();
        report["compositionGaps"] = gaps.OrderByDescending(x => x.Value).Take(80).ToDictionary(x => x.Key, x => (object)x.Value);
        report["matrixLog"] = mx.Log;
        report["corrections"] = new Dictionary<string, object> { { "scenarios", scen.Count(x => x.Corrections.Count > 0) }, { "expectations", scen.Sum(x => x.Corrections.Count) },
            { "bySource", scen.SelectMany(x => x.Corrections).GroupBy(CorrSource).OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => (object)g.Count()) } };
        report["scenarios"] = results;
        report["elapsedSec"] = clock.ElapsedMilliseconds / 1000;
        Directory.CreateDirectory(outDir);
        string jsonPath = Path.Combine(outDir, "Data host - drills.json");
        File.WriteAllText(jsonPath, js.Serialize(report), new UTF8Encoding(false));
        string planPath = Path.Combine(outDir, "Data host - live drill plan.json");
        File.WriteAllText(planPath, js.Serialize(plan), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outDir, "Data host - drills.md"), Markdown(report, results, perChamp, perItem, itemMeta, classes, classExamples, checkTotals, mx, plan), new UTF8Encoding(false));
        Out.WriteLine("wrote " + jsonPath + ", " + planPath + " and the .md");
        return 0;
    }

    static string Regex(string gap) { int i = gap.IndexOf(':'); return gap; }
    static string CorrSource(string line)
    {
        string[][] k = { new[] { "library fixer", "library fixer (projectile walls, recast timing, chain presses, Varesh, Shifu)" }, new[] { "newer-kits fixer", "newer-kits fixer (17 newer kits)" },
            new[] { "kit fixer", "kit fixer (first 11 kits)" }, new[] { "kit gate", "kit gate report measured rules" }, new[] { "consumed", "kit fixer: *Consume buffs are consumed" } };
        foreach (var x in k) if (line.IndexOf(x[0], StringComparison.Ordinal) >= 0) return x[1];
        return "data";
    }

    // ================================================================== one scenario
    static Obs RunOne(SimData data, DrillScenario s, EntityCodec codec)
    {
        var o = new Obs();
        try
        {
            var sim = new MatchSim(data) { Positions = PositionSource.Simulated };
            sim.BeginFrame(0, 0);
            var caster = sim.AddChampion(0, s.ChampionId, 1, s.CasterPos, s.Rites, null, null, s.CasterEnergy, null, null, s.Charged);
            caster.Aim = new Vector2(1, 0);
            if (s.CasterHealth.HasValue) caster.V.Health = s.CasterHealth.Value < 0 ? caster.V.MaxHealth + s.CasterHealth.Value : s.CasterHealth.Value;
            if (s.Rage > 0) caster.V.Rage = s.Rage;
            SimChampion enemy = null, ally = null;
            if (s.HasEnemy) { enemy = sim.AddChampion(1, DrillMatrix.DummyType, 2, s.EnemyPos, null); enemy.Aim = new Vector2(-1, 0); }
            if (s.HasAlly) { ally = sim.AddChampion(2, DrillMatrix.DummyType, 1, s.AllyPos, null, null, s.AllyHealth, null, null, null); ally.Aim = new Vector2(-1, 0); }
            sim.Step(0, 0, null);
            foreach (var p in s.Pre.Where(x => x.Kind == "buff"))
            {
                var tgt = p.Who == "enemy" ? enemy : p.Who == "ally" ? ally : caster;
                if (tgt != null) sim.ApplyExternalBuff(tgt, p.TypeId, p.Value, caster);
            }
            o.Events.AddRange(sim.Events);
            if (enemy != null) { o.Enemy0 = enemy.Position; o.EnemyHealth0 = enemy.Health; }
            if (ally != null) o.AllyHealth0 = ally.Health;
            o.Caster0 = caster.Position;
            var wireOf = new Dictionary<int, int>();
            Vector2 prevEnemy = enemy != null ? enemy.Position : default(Vector2); o.CasterAtPress = caster.Position; int finalPress = s.Presses.Last().Tick;
            // Retail client intake (oracle-findings §2; AbilitySystem.ClientIntake): a press is a key held for HoldTicks (2 = the live
            // observer's tap, 10 for a repeated chain-link key, as mixed-test/drill_schedule.py sends it). The client sends the cast on the
            // first held tick it is castable, or later from its queue (queueable block, until QueueTimeout 0.25 s after the last held tick).
            // Live presses reach the server already client-queued, so offline presses are fed at that tick too.
            var cps = new List<ClientPress>();
            { var seenKeys = new HashSet<string>(); foreach (var p in s.Presses) { string key = p.Slot + "/" + p.Ex; cps.Add(new ClientPress { P = p, Hold = seenKeys.Contains(key) ? ChainHoldTicks : TapHoldTicks }); seenKeys.Add(key); } }
            // Client -> server send delay (SendDelayTicks, default 2 = the live harness: 267 of 293 single-press live drills started
            // 2 ticks after the offline press). A sent press reaches the sim SendDelayTicks later; while one is in flight the client
            // (which already predicts that cast) sends nothing else.
            var inFlight = new List<KeyValuePair<int, DrillPress>>();
            var counterTrig = s.Pre.FirstOrDefault(x => x.Kind == "counterTrigger");
            for (int t = 1; t <= s.Ticks; t++)
            {
                if (counterTrig != null && enemy != null && t == (int)Math.Round(counterTrig.Value))
                {
                    var proj = data.Catalog.Find("Fireball");
                    if (proj != null)
                    {
                        var dir = new Vector2(-1, 0);
                        sim.Spawn(proj, enemy, 0, caster.Position + new Vector2(1.2f, 0), dir, caster.Position, "CastObject", null, positionIsStart: true);
                    }
                }
                var inp = new SeatInput { Aim = new Vector2(1, 0), AimLength = Math.Max(1, s.Distance) };
                var sendNow = new List<DrillPress>();
                var arrive = new List<DrillPress>();
                for (int q = 0; q < inFlight.Count; q++) if (inFlight[q].Key <= t) { arrive.Add(inFlight[q].Value); inFlight.RemoveAt(q--); }
                foreach (var cp in cps)
                {
                    if (cp.Done || cp.P.Tick > t) continue;
                    int lastHeld = cp.P.Tick + cp.Hold - 1; bool held = t <= lastHeld;
                    if (!ClientQueueModel || cp.P.ForceAbility != 0) { sendNow.Add(cp.P); cp.Done = true; continue; }
                    if (!held && !(cp.Queued && t - lastHeld <= QueueTimeoutTicks))
                    {
                        // never sent: the client's own check refused it (energy-short, cooldown ...); record it like a rejection
                        cp.Done = true;
                        o.Events.Add(new SimEvent { Kind = SimEventKind.Rejected, Tick = t, Seat = 0, TargetSeat = -1, Type = "client", Note = cp.LastReason ?? "?" });
                        continue;
                    }
                    if (sendNow.Count > 0 || inFlight.Count > 0) continue;   // one cast intake per client frame; nothing while a cast is in flight
                    string r = sim.ClientIntake(caster, cp.P.Slot, cp.P.Ex, t);
                    if (r == "send") { sendNow.Add(cp.P); cp.Done = true; cp.SentTick = t; }
                    else { cp.LastReason = r.Substring(r.IndexOf(':') + 1); if (r.StartsWith("queue") && held) cp.Queued = true; }
                }
                // the matrix writes cursors relative to the start pose; a press after a prefix moved the caster (recast after FrogLeap,
                // JetPack, LastMinute, GrandArrival...) aims the same offset from where the caster now stands, as a player re-aims
                Vector2 moved = caster.Position - o.Caster0; bool reAim = t > s.Presses[0].Tick && V2.Dist(caster.Position, o.Caster0) > 0.05f;
                foreach (var p in sendNow) { if (DrillMatrix.SendDelayTicks > 0 && ClientQueueModel && p.ForceAbility == 0) inFlight.Add(new KeyValuePair<int, DrillPress>(t + DrillMatrix.SendDelayTicks, p)); else arrive.Add(p); }
                foreach (var p in arrive)
                    inp.Presses.Add(new CastPress { Slot = p.Slot, Ex = p.Ex, AimDir = new Vector2(p.AimX, p.AimY), Cursor = p.CursorX.HasValue ? new Vector2(p.CursorX.Value, p.CursorY.Value) + (reAim ? moved : new Vector2(0, 0)) : (Vector2?)null, ForceAbility = p.ForceAbility });
                if (arrive.Contains(s.Presses.Last())) o.CasterAtPress = caster.Position;   // displacement of the final cast only (a recast's source may have moved the caster)
                sim.Step(t, t * DrillMatrix.MsPerTick, new Dictionary<int, SeatInput> { { 0, inp } });
                o.Events.AddRange(sim.Events);
                if (enemy != null)
                {
                    if (V2.Dist(prevEnemy, enemy.Position) > 1e-3f) { if (o.KbMoveFirst < 0) o.KbMoveFirst = t; o.KbMoveLast = t; }
                    prevEnemy = enemy.Position; o.MaxShieldEnemy = Math.Max(o.MaxShieldEnemy, enemy.Shield);
                }
                if (ally != null) { o.MaxShieldAlly = Math.Max(o.MaxShieldAlly, ally.Shield); if (ally.Shield > 0 && o.ShieldTickAlly < 0) o.ShieldTickAlly = t; }
                if (enemy != null && enemy.Shield > 0 && o.ShieldTickEnemy < 0) o.ShieldTickEnemy = t;
                o.MaxShieldCaster = Math.Max(o.MaxShieldCaster, caster.Shield);
                if (codec != null) Decode(sim, codec, wireOf, o, t);
            }
            if (enemy != null) { o.EnemyEnd = enemy.Position; o.EnemyHealthEnd = enemy.Health; }
            if (ally != null) o.AllyHealthEnd = ally.Health;
            o.CasterEnd = caster.Position; o.CasterEnergyEnd = caster.Energy;
            o.Gaps = sim.Gaps;
        }
        catch (Exception e) { o.Error = e.GetType().Name + ": " + e.Message + " @ " + (e.StackTrace ?? "").Split('\n').FirstOrDefault(); }
        return o;
    }

    sealed class ClientPress { public DrillPress P; public int Hold, SentTick = -1; public bool Queued, Done; public string LastReason; }
    public static bool ClientQueueModel = Environment.GetEnvironmentVariable("DRILL_CLIENT_QUEUE") != "0";
    public const int TapHoldTicks = 2, ChainHoldTicks = 10;
    const int QueueTimeoutTicks = 7;   // QueueTimeout 0.25 s at 34 ms ticks

    [ThreadStatic] static RemovalDecoder removalDecoder;
    static void Decode(MatchSim sim, EntityCodec codec, Dictionary<int, int> wireOf, Obs o, int t)
    {
        var snap = sim.Snapshot(0); o.Snapshots++;
        var r2 = new NetBufferIn(snap.WorldBytes, snap.WorldBits, 0);
        try
        {
            r2.ReadBoolean(); r2.ReadRangedInteger(0, 131071); r2.ReadRangedInteger(0, 4194303);
            int nrem = r2.ReadRangedInteger(0, 63);
            for (int q = 0; q < nrem; q++) { int idx = r2.ReadRangedInteger(0, 1023); r2.ReadRangedInteger(0, 255); bool pay = r2.ReadBoolean(); if (pay) { var rec = new RemovalRecord { Index = idx, HasPayload = true }; (removalDecoder ?? (removalDecoder = new RemovalDecoder(codec.Schema))).Read(ref r2, rec); o.RemovalPayloads++; } wireOf.Remove(idx); }
            int cnt = r2.ReadRangedInteger(0, 1023);
            for (int q = 0; q < cnt; q++)
            {
                int len = r2.ReadRangedInteger(0, 16383); var bytes = r2.ReadBytes((len + 7) / 8); o.Entries++;
                try
                {
                    var b = new NetBufferIn(bytes, len, 0); bool spn; int index, gen, wr; EntityCodec.PeekHeader(ref b, out spn, out index, out gen, out wr);
                    int known; if (spn) wireOf[index] = wr; else if (!wireOf.TryGetValue(index, out known)) throw new Exception("update to unknown index " + index); else wr = known;
                    var en = codec.Decode(new NetBufferIn(bytes, len, 0), spn ? 0 : wr);
                    if (en.Components != null && en.Components.Any(c => c is RawComponentPayload)) throw new Exception("raw component remainder on " + en.Schema.Name);
                    o.EntriesOk++;
                }
                catch (Exception ex) { o.EntriesFail++; if (o.WireErrors.Count < 3) o.WireErrors.Add("t" + t + ": " + ex.Message); }
            }
        }
        catch (Exception ex) { o.EntriesFail++; if (o.WireErrors.Count < 3) o.WireErrors.Add("t" + t + " envelope: " + ex.Message); }
    }

    // ================================================================== compare
    static int SeatOf(string seat) { return seat == "enemy" ? 1 : seat == "ally" ? 2 : 0; }

    static List<CheckResult> Evaluate(DrillScenario s, Obs o)
    {
        var res = new List<CheckResult>();
        var ev = o.Events;
        var started = ev.Where(e => e.Kind == SimEventKind.CastStarted && e.Seat == 0).ToList();
        var finalPress = s.Presses.Last();
        var mine = started.Where(e => e.TypeId == s.AbilityId).ToList();
        var startedAtFinal = started.Where(e => e.Tick >= finalPress.Tick).ToList();
        var released = ev.Where(e => e.Kind == SimEventKind.Released && e.Seat == 0 && e.TypeId == s.AbilityId && e.Tick >= finalPress.Tick).ToList();
        var rel = released.Count > 0 ? released[0] : (SimEvent?)null;
        int relTick = rel.HasValue ? rel.Value.Tick : -1;
        Func<SimEvent, bool> isCo = e => e.TypeId == s.CastObjectId || (e.Type != null && s.CastObject != null && e.Type == s.CastObject);
        int from = relTick >= 0 ? relTick : finalPress.Tick;
        var prefix = new HashSet<string>(s.PrefixObjects);
        // object identity (kit fixer: prefix-cast hits were counted as the recast's hit): hits of the cast object's type while an earlier object of the
        // same type from a prefix press still lives cannot be attributed by type name; they are excluded and reported
        var coSpawns = ev.Where(e => e.Kind == SimEventKind.Spawn && e.Seat == 0 && isCo(e)).OrderBy(e => e.Tick).ToList();
        var earlier = coSpawns.Where(e => e.Tick < from).Select(sp => new { From = sp.Tick, To = ev.Where(r => r.Kind == SimEventKind.Remove && r.Type == sp.Type && r.Tick >= sp.Tick && (sp.EntityIndex < 0 || r.EntityIndex == sp.EntityIndex)).Select(r => r.Tick).DefaultIfEmpty(int.MaxValue).First() }).ToList();
        Func<SimEvent, bool> prefixLive = e => isCo(e) && earlier.Any(x => x.From <= e.Tick && x.To >= e.Tick);
        int excluded = ev.Count(e => (e.Kind == SimEventKind.Hit || e.Kind == SimEventKind.Heal) && e.Seat == 0 && e.Tick >= from && prefixLive(e));
        // consequences of a prefix object that lands after the final release (Quicksand before its SandStruck recast, LunarStrike before Lunatic):
        // seat events on a tick where a prefix object hit or landed and the cast object did not are the prefix's (its GradualSlow / Petrify)
        var prefixTicks = new HashSet<int>(ev.Where(e => (e.Kind == SimEventKind.Hit || e.Kind == SimEventKind.Remove) && e.Seat == 0 && prefix.Contains(e.Type ?? "")).Select(e => e.Tick));
        var coTicks = new HashSet<int>(ev.Where(e => (e.Kind == SimEventKind.Hit || e.Kind == SimEventKind.Heal || e.Kind == SimEventKind.Remove) && isCo(e)).Select(e => e.Tick));
        Func<SimEvent, bool> prefixTick = e => !isCo(e) && prefixTicks.Contains(e.Tick) && !coTicks.Contains(e.Tick);
        Func<SimEvent, int, bool> hitOn = (e, st) => (e.Kind == SimEventKind.Hit || e.Kind == SimEventKind.Heal) && e.Seat == 0 && e.TargetSeat == st && e.Tick >= from && !prefix.Contains(e.Type ?? "") && !prefixLive(e) && !prefixTick(e);
        Func<SimEvent, int, bool> buffOn = (e, st) => e.Kind == SimEventKind.Spawn && e.Seat == 0 && e.TargetSeat == st && st != 0 && e.Tick >= from && e.Category != "External" && e.Category != "CastObject" && !prefix.Contains(e.Type ?? "") && !prefixTick(e);
        foreach (var x in s.Expected)
        {
            var c = new CheckResult { Check = x.Check, Seat = x.Seat, Rule = x.Rule, Owner = x.Owner ?? "?", Expected = x.Show() };
            string observed = null; bool? ok = null; int tick = -1;
            int seat = SeatOf(x.Seat);
            switch (x.Check)
            {
                case "cast.started":
                    {
                        bool st = mine.Any(e => e.Tick >= finalPress.Tick);
                        observed = st ? "yes t" + mine.First(e => e.Tick >= finalPress.Tick).Tick : startedAtFinal.Count > 0 ? "no (started " + startedAtFinal[0].Type + " t" + startedAtFinal[0].Tick + ")" : "no" + Rejection(ev);
                        ok = x.Bool == st; tick = finalPress.Tick; break;
                    }
                case "cast.rejected":
                    {
                        var rj = ev.Where(e => e.Kind == SimEventKind.Rejected && e.Seat == 0 && e.Tick >= finalPress.Tick).ToList();
                        observed = rj.Count == 0 ? "none" : string.Join(",", rj.Select(e => e.Note).Distinct());
                        ok = rj.Any(e => e.Note != null && e.Note.Contains(x.Text)); tick = finalPress.Tick; break;
                    }
                case "cast.release":
                    observed = relTick >= 0 ? "t" + relTick : "no release"; tick = x.Tick ?? -1;
                    ok = relTick >= 0 && Math.Abs(relTick - x.Tick.Value) <= x.TickTol; break;
                case "energy.release":
                    observed = rel.HasValue ? rel.Value.Amount.ToString("0.##") : "no release"; tick = relTick;
                    ok = rel.HasValue && Math.Abs(rel.Value.Amount - x.Num.Value) <= x.Tol + 1e-6; break;
                case "spawn.castObject":
                    {
                        var sp = ev.Where(e => e.Kind == SimEventKind.Spawn && e.Seat == 0 && isCo(e) && e.Tick >= finalPress.Tick).ToList();
                        observed = sp.Count == 0 ? "not spawned" : "t" + sp[0].Tick; tick = x.Tick ?? -1;
                        ok = sp.Count > 0 && x.Tick.HasValue && Math.Abs(sp[0].Tick - x.Tick.Value) <= x.TickTol; break;
                    }
                case "hit":
                    {
                        var h = ev.Where(e => hitOn(e, seat)).ToList(); var bh = ev.Where(e => buffOn(e, seat)).ToList();
                        double sh = seat == 1 ? o.MaxShieldEnemy : seat == 2 ? o.MaxShieldAlly : 0;
                        bool any = h.Count > 0 || bh.Count > 0 || sh > 0;
                        observed = !any ? "no" : h.Count > 0 ? "yes t" + h[0].Tick + " " + h[0].Type : bh.Count > 0 ? "yes (buff " + bh[0].Type + " t" + bh[0].Tick + ")" : "yes (shield " + sh + ")"; tick = h.Count > 0 ? h[0].Tick : bh.Count > 0 ? bh[0].Tick : relTick;
                        ok = x.Bool == any; break;
                    }
                case "hit.tick":
                    {
                        var h = ev.Where(e => hitOn(e, seat)).ToList(); var bh = ev.Where(e => buffOn(e, seat)).ToList(); int ft = h.Count > 0 ? h[0].Tick : bh.Count > 0 ? bh[0].Tick : -1; if (bh.Count > 0 && ft > bh[0].Tick) ft = bh[0].Tick;
                        // a shield-only hit (Molten Chains EX ally shield: the 'hit' check already counts it) lands on its first shielded tick
                        int sht = seat == 1 ? o.ShieldTickEnemy : seat == 2 ? o.ShieldTickAlly : -1; if (ft < 0 && sht >= from && !(prefixTicks.Contains(sht) && !coTicks.Contains(sht))) ft = sht;
                        observed = ft < 0 ? "no hit" : "t" + ft; tick = x.Tick.Value;
                        ok = ft >= 0 && Math.Abs(ft - x.Tick.Value) <= x.TickTol; break;
                    }
                case "damage": case "heal":
                    {
                        var kind = x.Check == "damage" ? SimEventKind.Hit : SimEventKind.Heal;
                        var h = ev.Where(e => e.Kind == kind && e.Seat == 0 && e.TargetSeat == seat && e.Note != "tick" && e.Tick >= from && !prefix.Contains(e.Type ?? "") && !prefixLive(e)).ToList();
                        double direct = h.Where(isCo).Sum(e => e.Amount); double all = h.Sum(e => e.Amount);
                        observed = direct.ToString("0.##") + (Math.Abs(all - direct) > 0.01 ? " (all direct sources " + all.ToString("0.##") + ": " + string.Join(",", h.Where(e => !isCo(e)).Select(e => e.Type).Distinct().Take(3)) + ")" : "");
                        tick = h.Count > 0 ? h[0].Tick : relTick;
                        ok = Math.Abs(direct - x.Num.Value) <= x.Tol; break;
                    }
                case "shield":
                    {
                        double m = seat == 1 ? o.MaxShieldEnemy : seat == 2 ? o.MaxShieldAlly : o.MaxShieldCaster;
                        observed = m.ToString("0.##"); ok = Math.Abs(m - x.Num.Value) <= x.Tol; tick = relTick; break;
                    }
                case "energy.final":
                    observed = o.CasterEnergyEnd.ToString("0.##"); ok = Math.Abs(o.CasterEnergyEnd - x.Num.Value) <= x.Tol; tick = s.Ticks; break;
                case "knockback":
                    {
                        var kb = ev.Where(e => e.Kind == SimEventKind.Spawn && e.Category == "Knockback" && e.TargetSeat == seat).ToList();
                        observed = kb.Count == 0 ? "no" : "yes t" + kb[0].Tick + " " + kb[0].Type; tick = kb.Count > 0 ? kb[0].Tick : relTick;
                        ok = x.Bool == (kb.Count > 0); break;
                    }
                case "knockback.distance":
                    {
                        double d = V2.Dist(o.Enemy0, o.EnemyEnd); observed = d.ToString("0.###") + (o.KbMoveFirst >= 0 ? " (moved t" + o.KbMoveFirst + "-t" + o.KbMoveLast + ")" : ""); tick = o.KbMoveFirst;
                        ok = Math.Abs(d - x.Num.Value) <= x.Tol; break;
                    }
                case "caster.displacement":
                    {
                        double d = V2.Dist(o.CasterAtPress, o.CasterEnd); observed = d.ToString("0.###") + (s.Presses.Count > 1 ? " (from the final press pose)" : ""); ok = Math.Abs(d - x.Num.Value) <= x.Tol; tick = relTick; break;
                    }
                default:
                    if (x.Check.StartsWith("buff:"))
                    {
                        string bn = x.Check.Substring(5);
                        var b = ev.Where(e => e.Kind == SimEventKind.Spawn && e.Type == bn && e.TargetSeat == seat && e.Tick >= finalPress.Tick).ToList();
                        observed = b.Count == 0 ? "no" : "yes t" + b[0].Tick; tick = b.Count > 0 ? b[0].Tick : relTick;
                        ok = x.Bool == (b.Count > 0);
                    }
                    else if (x.Check.StartsWith("duration:"))
                    {
                        string bn = x.Check.Substring(9);
                        // the buff's actual lifetime (spawn -> removal on the world clock), not only its spawned Duration: a buff the
                        // sim never removed (DestroyAfterDuration False without a removal rule) used to pass on its nominal Duration
                        var b = ev.Where(e => e.Kind == SimEventKind.Spawn && e.Type == bn && e.TargetSeat == seat && e.Tick >= finalPress.Tick).ToList();
                        tick = b.Count > 0 ? b[0].Tick : relTick;
                        if (b.Count == 0) { observed = "not spawned"; ok = false; break; }
                        var bsp = b[0];
                        var brm = ev.FirstOrDefault(e => e.Kind == SimEventKind.Remove && e.Tick >= bsp.Tick && (bsp.EntityIndex >= 0 ? e.EntityIndex == bsp.EntityIndex : e.Type == bn));
                        // a reapplication that replaced this instance (MaxPerOwnerOnTarget, area re-hits) continues the buff: measure the
                        // instance that finally ends (expiry or another cause), as the buff's applied duration
                        int hops = 0;
                        while (brm.Type != null && brm.Note == "Replaced" && hops++ < 20)
                        {
                            var nsp = ev.FirstOrDefault(e => e.Kind == SimEventKind.Spawn && e.Type == bn && e.TargetSeat == seat && e.Tick >= brm.Tick && e.EntityIndex != bsp.EntityIndex);
                            if (nsp.Type == null) break;
                            bsp = nsp;
                            brm = ev.FirstOrDefault(e => e.Kind == SimEventKind.Remove && e.Tick >= bsp.Tick && (bsp.EntityIndex >= 0 ? e.EntityIndex == bsp.EntityIndex : e.Type == bn));
                        }
                        if (brm.Type == null) { observed = "spawned Duration " + bsp.Amount.ToString("0.###") + ", not removed by t" + s.Ticks; ok = false; break; }
                        double life = (brm.Tick - bsp.Tick) * DrillMatrix.MsPerTick / 1000.0;
                        observed = life.ToString("0.###") + " (spawned Duration " + bsp.Amount.ToString("0.###") + ", t" + bsp.Tick + "-t" + brm.Tick + ")";
                        ok = Math.Abs(life - x.Num.Value) <= x.Tol + DrillMatrix.MsPerTick / 1000.0;   // world-clock removal: up to one tick after Duration
                    }
                    else if (x.Check.StartsWith("remove:"))
                    {
                        string bn = x.Check.Substring(7);
                        var sp = ev.FirstOrDefault(e => e.Kind == SimEventKind.Spawn && e.Type == bn && e.Seat == 0 && e.Tick >= finalPress.Tick);
                        var rm = sp.Type == null ? null : (SimEvent?)ev.FirstOrDefault(e => e.Kind == SimEventKind.Remove && e.Type == bn && e.Tick >= sp.Tick && (sp.EntityIndex < 0 || e.EntityIndex == sp.EntityIndex));
                        bool has = rm.HasValue && rm.Value.Type != null;
                        observed = sp.Type == null ? "not spawned" : has ? "t" + rm.Value.Tick + " (" + rm.Value.Note + ")" : "not removed by t" + s.Ticks; tick = x.Tick ?? -1;
                        ok = has && x.Tick.HasValue && Math.Abs(rm.Value.Tick - x.Tick.Value) <= x.TickTol;
                    }
                    else if (x.Check.StartsWith("rite.trigger:"))
                    {
                        string bn = x.Check.Substring(13);
                        var sp = ev.Where(e => e.Kind == SimEventKind.Spawn && e.Type == bn).ToList();
                        var sk = ev.Where(e => e.Kind == SimEventKind.TriggerSkipped).Select(e => e.Type).Distinct().ToList();
                        observed = sp.Count > 0 ? "spawned t" + sp[0].Tick + " on s" + sp[0].TargetSeat : "not spawned" + (sk.Count > 0 ? " (trigger skipped: " + string.Join(",", sk) + ")" : "");
                    }
                    break;
            }
            c.Observed = (observed ?? "-") + (excluded > 0 && (x.Check == "hit" || x.Check == "damage" || x.Check == "heal" || x.Check == "hit.tick") ? " (" + excluded + " hits excluded: a prefix object of the same type was alive)" : ""); c.Tick = tick;
            c.Status = x.Unknown || ok == null ? "unknown" : ok.Value ? "pass" : "fail";
            res.Add(c);
        }
        return res;
    }

    static string Rejection(List<SimEvent> ev)
    {
        var rj = ev.Where(e => e.Kind == SimEventKind.Rejected && e.Seat == 0).Select(e => e.Type + ":" + e.Note).Distinct().ToList();
        return rj.Count == 0 ? "" : " (rejected " + string.Join(",", rj.Take(3)) + ")";
    }

    // ================================================================== live drill plan
    static readonly string[] SlotKeys = { "", "M1", "M2", "Space", "Q", "E", "R", "F", "Slot8" };
    static Dictionary<string, object> LivePlan(DrillMatrix mx, List<DrillScenario> scen)
    {
        var list = new List<object>();
        foreach (var s in scen)
        {
            var seats = new List<object>();
            seats.Add(new Dictionary<string, object> { { "seat", 0 }, { "role", "caster" }, { "champion", s.Champion }, { "championType", s.ChampionType }, { "team", 1 }, { "battlerites", s.Rites.Select(r => mx.Rites.Info(r) == null ? r.ToString() : mx.Rites.Info(r).Type.Name).ToList() },
                { "goal", new[] { Math.Round(s.CasterPos.X, 3), Math.Round(s.CasterPos.Y, 3) } }, { "face", new[] { 1, 0 } } });
            if (s.HasEnemy) seats.Add(new Dictionary<string, object> { { "seat", 1 }, { "role", "enemy target (no input after reaching the goal)" }, { "team", 2 }, { "goal", new[] { Math.Round(s.EnemyPos.X, 3), Math.Round(s.EnemyPos.Y, 3) } } });
            if (s.HasAlly) seats.Add(new Dictionary<string, object> { { "seat", 2 }, { "role", "ally target (no input after reaching the goal)" }, { "team", 1 }, { "goal", new[] { Math.Round(s.AllyPos.X, 3), Math.Round(s.AllyPos.Y, 3) } } });
            var inputs = s.Presses.Select(p => (object)new Dictionary<string, object> { { "seat", 0 }, { "ageTicks", p.Tick }, { "holdTicks", 1 }, { "inputFlag", "Ability" + p.Slot }, { "binding", SlotKeys[Math.Min(8, Math.Max(0, p.Slot))] + (p.Ex ? " EX" : "") }, { "ex", p.Ex },
                { "aimDirection", new[] { p.AimX, p.AimY } }, { "aimLength", Math.Round(p.CursorX.HasValue ? Math.Abs(p.CursorX.Value - s.CasterPos.X) : s.Distance, 3) }, { "note", p.Why } }).ToList();
            list.Add(new Dictionary<string, object> {
                { "id", s.Id }, { "champion", s.Champion }, { "ability", s.Ability }, { "rite", s.Rite }, { "variant", s.Variant }, { "target", s.Target.ToString() },
                { "preconditions", s.Pre.Select(p => p.ToString()).ToList() }, { "seats", seats }, { "inputs", inputs }, { "observeTicks", s.Ticks },
                { "expect", s.Expected.Where(e => !e.Unknown).Select(e => e.Check + (e.Seat != null ? "@" + e.Seat : "") + " = " + e.Show()).ToList() } });
        }
        return new Dictionary<string, object> {
            { "scope", "Scripted observer inputs for the native-client harness (work/arena-native/mixed-test) to replay the offline drills through the live host in DATAHOST_MODE=sim. Ages are ticks after all seats stand at their goals (the harness's fight-start age, mixedTick - mixedFightStart, plus a settle margin). Not run yet." },
            { "map", "37bc7bd5353c26b4e93cb844b3c67c12 (Mount Araz, the sim default)" },
            { "conventions", new Dictionary<string, object> { { "aim", "AimDirection (+X = east in map coordinates), AimLength = cursor distance" }, { "inputFlag", "InputFlags.Ability<slot> held for holdTicks; EX = the EX binding of that slot (Ability<slot> with the EX modifier the stock hotbar uses)" }, { "targets", "target seats walk to their goal and send no input; live targets are real champions, not TutorialDummy, so health/energy expectations are compared as deltas" }, { "preconditions", "energy and Rage need a host-side seed (DATAHOST_MODE=sim test hook) or an earn phase; buff preconditions need the host to apply the buff" } } },
            { "scenarios", list.Count }, { "drills", list } };
    }

    // ================================================================== markdown
    static string Markdown(Dictionary<string, object> report, List<Dictionary<string, object>> results, SortedDictionary<string, int[]> perChamp, SortedDictionary<string, int[]> perItem,
        Dictionary<string, string[]> meta, Counter classes, Dictionary<string, List<string>> examples, SortedDictionary<string, int[]> checkTotals, DrillMatrix mx, Dictionary<string, object> plan)
    {
        var sb = new StringBuilder();
        var tot = (Dictionary<string, object>)report["totals"];
        sb.AppendLine("# Data host - isolated per-ability drills");
        sb.AppendLine();
        sb.AppendLine("Generated " + report["generated"] + " by `dataserver/bin/DrillRunner.exe` (sources `dataserver/Drills/`, build `build_drills.ps1`). Machine-readable: `Data host - drills.json`; live plan: `Data host - live drill plan.json`.");
        sb.AppendLine();
        sb.AppendLine("Each scenario: one champion at a fixed open site facing +X, TutorialDummy targets that never act, a fresh `MatchSim`, expectations from retail constants (battlerites through `RiteLoadout.Effective`) and the measured rules in `specs/*.md`. `unknown` = no rule; only the observation is kept. Clock: " + report["clock"] + ". " + report["site"] + ". Dummy: " + report["dummy"] + ".");
        sb.AppendLine();
        sb.AppendLine("## Totals");
        sb.AppendLine();
        sb.AppendLine("| scenarios | pass | fail | unknown |"); sb.AppendLine("| ---: | ---: | ---: | ---: |");
        sb.AppendLine("| " + tot["scenarios"] + " | " + tot["pass"] + " | " + tot["fail"] + " | " + tot["unknown"] + " |");
        sb.AppendLine();
        var w = (Dictionary<string, object>)tot["wire"];
        sb.AppendLine("Wire validity: " + w["decodedOk"] + "/" + w["entries"] + " snapshot entries decoded over " + w["snapshots"] + " snapshots (" + w["failed"] + " failed).");
        sb.AppendLine();
        sb.AppendLine("Checks by kind:");
        sb.AppendLine();
        sb.AppendLine("| check | pass | fail | unknown |"); sb.AppendLine("| --- | ---: | ---: | ---: |");
        foreach (var k in checkTotals) sb.AppendLine("| " + k.Key + " | " + k.Value[0] + " | " + k.Value[1] + " | " + k.Value[2] + " |");
        sb.AppendLine();
        sb.AppendLine("## Per champion");
        sb.AppendLine();
        sb.AppendLine("| champion | kit script | scenarios | pass | fail | unknown |"); sb.AppendLine("| --- | --- | ---: | ---: | ---: | ---: |");
        var kits = (SortedDictionary<string, string>)report["kits"];
        foreach (var k in perChamp) sb.AppendLine("| " + k.Key + " | " + (kits.ContainsKey(k.Key) ? kits[k.Key] : "-") + " | " + k.Value[3] + " | " + k.Value[0] + " | " + k.Value[1] + " | " + k.Value[2] + " |");
        sb.AppendLine();
        sb.AppendLine("## Failed scenarios by first divergence (check | suggested owner)");
        sb.AppendLine();
        sb.AppendLine("| class | scenarios | examples |"); sb.AppendLine("| --- | ---: | --- |");
        foreach (Dictionary<string, object> c in (List<Dictionary<string, object>>)report["firstDivergenceClasses"]) sb.AppendLine("| " + c["class"] + " | " + c["scenarios"] + " | " + Esc(string.Join(", ", ((List<string>)c["examples"]).Take(3))) + " |");
        sb.AppendLine();
        sb.AppendLine("## Failed checks by class (includes checks downstream of the first divergence)");
        sb.AppendLine();
        sb.AppendLine("| class | failed checks | example |"); sb.AppendLine("| --- | ---: | --- |");
        foreach (var c in classes.OrderByDescending(x => x.Value).Take(40)) sb.AppendLine("| " + c.Key + " | " + c.Value + " | " + Esc(examples[c.Key].FirstOrDefault()) + " |");
        sb.AppendLine();
        sb.AppendLine("## Expectation corrections from replay evidence");
        sb.AppendLine();
        sb.AppendLine("Constants-only expectations that replays proved wrong were corrected in `Drills/Matrix.cs` (generic rules in the hit/cast model, per-object rules in `DrillMatrix.Correct`). Numbers still come from retail constants (object or rite); the evidence named in brackets is the replay source: library fixer (projectile walls, recast timing, chain presses, Varesh consume, Shifu per-hit knockback), kit fixer for the first 11 kits, newer-kits fixer for the other 17, and the `Data host - <Champion> kit gate.json` measured rules/findings.");
        sb.AppendLine();
        var corr = (Dictionary<string, object>)report["corrections"];
        sb.AppendLine("Corrected expectations: " + corr["expectations"] + " in " + corr["scenarios"] + " scenarios.");
        sb.AppendLine();
        sb.AppendLine("| evidence | corrected expectations |"); sb.AppendLine("| --- | ---: |");
        foreach (var kv in (Dictionary<string, object>)corr["bySource"]) sb.AppendLine("| " + Esc(kv.Key) + " | " + kv.Value + " |");
        sb.AppendLine();
        foreach (var g in results.Where(r => ((List<string>)r["corrections"]).Count > 0).GroupBy(r => (string)r["champion"]).OrderBy(g => g.Key))
        {
            sb.AppendLine("<details><summary>" + g.Key + " (" + g.Count() + " scenarios)</summary>");
            sb.AppendLine();
            foreach (var r in g) foreach (var l in (List<string>)r["corrections"]) sb.AppendLine("- `" + r["id"] + "` " + Esc(l));
            sb.AppendLine();
            sb.AppendLine("</details>");
            sb.AppendLine();
        }
        sb.AppendLine("## Per ability / battlerite");
        sb.AppendLine();
        sb.AppendLine("Evidence: `replay` = the item (ability, cast object or rite) has v410/v409 replay evidence (roster readiness v410 releases or rite equipped, or kit gate checks); `drill-only` = only these drills exercise it.");
        sb.AppendLine();
        sb.AppendLine("| champion | item | group | family | kit script | evidence | scenarios | pass | fail | unknown |"); sb.AppendLine("| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: |");
        foreach (var k in perItem.OrderBy(x => meta[x.Key][0]).ThenBy(x => meta[x.Key][2]).ThenBy(x => meta[x.Key][1]))
        { var m = meta[k.Key]; sb.AppendLine("| " + m[0] + " | " + m[1] + " | " + m[2] + " | " + m[5] + " | " + (m[6] == "" ? "-" : m[6]) + " | " + m[3] + " | " + k.Value[3] + " | " + k.Value[0] + " | " + k.Value[1] + " | " + k.Value[2] + " |"); }
        sb.AppendLine();
        sb.AppendLine("## Coverage: replay evidence vs drill-only");
        sb.AppendLine();
        sb.AppendLine("| champion | ability items (replay / drill-only) | rites (replay / drill-only) | drill pass / fail / unknown |"); sb.AppendLine("| --- | --- | --- | --- |");
        foreach (var g in meta.Values.GroupBy(m => m[0]).OrderBy(g => g.Key))
        {
            int ar = g.Count(m => m[2] == "ability" && m[3] == "replay"), ad = g.Count(m => m[2] == "ability" && m[3] != "replay"), rr = g.Count(m => m[2] == "rite" && m[3] == "replay"), rd = g.Count(m => m[2] == "rite" && m[3] != "replay");
            int[] pc = perChamp[g.Key];
            sb.AppendLine("| " + g.Key + " | " + ar + " / " + ad + " | " + rr + " / " + rd + " | " + pc[0] + " / " + pc[1] + " / " + pc[2] + " |");
        }
        sb.AppendLine();
        sb.AppendLine("## Failures (first divergence)");
        sb.AppendLine();
        foreach (var g in results.Where(r => (string)r["status"] == "fail").GroupBy(r => (string)r["champion"]).OrderBy(g => g.Key))
        {
            sb.AppendLine("### " + g.Key + " (" + g.Count() + ")");
            sb.AppendLine();
            foreach (var r in g.Take(80)) sb.AppendLine("- `" + r["id"] + "`: " + Esc((string)r["firstDivergence"]));
            if (g.Count() > 80) sb.AppendLine("- ... " + (g.Count() - 80) + " more in the JSON");
            sb.AppendLine();
        }
        sb.AppendLine("## Live drill plan (not run)");
        sb.AppendLine();
        sb.AppendLine("`Data host - live drill plan.json` lists " + plan["scenarios"] + " scenarios with per-seat goals and scripted inputs (age in ticks, `InputFlags.Ability<slot>`, EX, aim direction and length) for the native-client harness in `work/arena-native/mixed-test`. To run later (needs the game clients, so not done here):");
        sb.AppendLine();
        sb.AppendLine("1. Stage the live host with the sim bridge: `build_data_host.ps1`, then start the host with `DATAHOST_MODE=sim` (Host/HostSim.cs: MatchSim owns champions, casts, objects, buffs, vitals).");
        sb.AppendLine("2. Build an observer with `mixed-test/build_observer.py`; add a `-mixedDrillPlan <path> -mixedDrillId <id>` switch to `MixedObserver.MixedInput` that, for the caster seat, walks to `goal`, faces `face`, and at `ageTicks` sets `InputFlags.Ability<slot>` (EX binding when `ex`) with `AimDirection`/`AimLength`; target seats walk to their goal and send no input.");
        sb.AppendLine("3. `run_mixed.py 4 --roster <caster>,<target>,... --host <staged host> --observer <observer>` per scenario group (one champion per run, scenarios back to back with a reset between), with the drill-plan arguments passed through.");
        sb.AppendLine("4. Score from the client replays: decode with `RoundTripTest`/`ReplayReader` and compare the `expect` list of each drill (release tick, cast object spawn, hit, damage/heal deltas, buff durations, removals) exactly as `DrillRunner` does offline. Energy/Rage/buff preconditions need a host seed hook in `DATAHOST_MODE=sim` (or an earn phase before the drill).");
        sb.AppendLine();
        sb.AppendLine("## Matrix log");
        sb.AppendLine();
        foreach (var l in mx.Log) sb.AppendLine("- " + l);
        return sb.ToString();
    }
    static string Esc(string s) { return s == null ? "" : s.Replace("|", "\\|"); }
}
