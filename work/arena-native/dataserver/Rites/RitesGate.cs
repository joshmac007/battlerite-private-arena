// RitesGate.exe [report.json] [coverage-map.json] [releases.json]
// 1. Classifies the 467 champion battlerites (RiteCatalog rules) and reports counts/members per class.
// 2. Replays: decodes BattleriteStateSystem.EquippedBattlerites per champion and compares every spawn-time synced Float that
//    mirrors a constant of its type (Range = C.Range - SpawnOffset.y) against base data and against RiteLoadout.Effective.
// 3. Releases (outputs/Battlerite - v410 attributed original releases.json): cooldown bounds, charges, energy and ability
//    variants explained or not by the caster's equipped rites (the cast-gate exceptions).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using DataHost;
using DataHost.Rites;

static class RitesGate {
    static StreamWriter Out;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static RetailCatalog cat; static RiteCatalog rites;

    static int Main(string[] a) { RetailBoot.Install(); return Run(a); }

    static string Repo { get { return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\..")); } }

    static int Run(string[] a) {
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        System.Threading.Thread.CurrentThread.CurrentCulture = Inv;
        string report = a.Length > 0 ? a[0] : Path.Combine(Repo, @"outputs\Data host - rites gate.json");
        string coverage = a.Length > 1 ? a[1] : Path.Combine(Repo, @"outputs\Battlerite - template coverage map.json");
        string releases = a.Length > 2 ? a[2] : Path.Combine(Repo, @"outputs\Battlerite - v410 attributed original releases.json");
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        cat = RetailCatalog.Load(RetailPaths.GameRoot);
        // the 467 champion rites of the coverage map (with champion names)
        var ids = new List<KeyValuePair<int, string>>();
        var cov = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(coverage));
        foreach (Dictionary<string, object> ch in (object[])cov["champions"])
            foreach (Dictionary<string, object> o in (object[])ch["kit"])
                if ((string)o["template"] == "Upgrade") ids.Add(new KeyValuePair<int, string>(Convert.ToInt32(o["id"]), (string)ch["champion"]));
        rites = new RiteCatalog(cat, ids);
        Out.WriteLine("rites " + rites.Rites.Count);

        var result = new Dictionary<string, object>();
        result["scope"] = "Battlerite (Upgrade) engine gate: rule-based classification of the 467 champion rites (Rites/RiteEngine.cs) and replay evidence from the 6 v410 recordings: spawn-time synced constants predicted from BattleriteStateSystem.EquippedBattlerites, and cast-gate cooldown/charge/energy/variant exceptions checked against the caster's equipped rites.";
        result["generated"] = DateTime.Now.ToString("s");
        result["classification"] = Classification();
        var replay = ReplayCheck();
        result["syncedConstants"] = replay;
        result["releases"] = ReleaseChecks(js, releases);
        result["summary"] = Summary(result);
        File.WriteAllText(report, Json(result), new UTF8Encoding(false));
        Out.WriteLine("wrote " + report);
        return 0;
    }

    // ------------------------------------------------------------------ 1. classification
    static object Classification() {
        var d = new Dictionary<string, object>();
        var classes = Enum.GetValues(typeof(RiteClass)).Cast<RiteClass>().ToList();
        var multi = new Dictionary<string, object>(); var primary = new Dictionary<string, object>(); var members = new Dictionary<string, object>();
        foreach (var c in classes) {
            multi[Label(c)] = rites.Rites.Count(r => r.Classes.Contains(c));
            primary[Label(c)] = rites.Rites.Count(r => r.Primary == c);
            members[Label(c)] = rites.Rites.Where(r => r.Primary == c).OrderBy(r => r.Champion).ThenBy(r => r.Type.Name).Select(r => r.Champion + ":" + r.Type.Name).ToArray();
        }
        d["rites"] = rites.Rites.Count;
        d["withCooldownComponent"] = rites.Rites.Count(r => r.HasCooldownComponent);
        d["withoutAbilityType"] = rites.Rites.Where(r => r.Ability == null).Select(r => r.Champion + ":" + r.Type.Name).ToArray();
        d["ritesPerClass_multiLabel"] = multi;
        d["ritesPerClass_primary"] = primary;
        d["primaryOrder"] = "Variant > Trigger > Resource(applied) > NumericModifier(applied) > Resource(any) > Hook";
        d["membersByPrimaryClass"] = members;
        var allE = rites.Rites.SelectMany(r => r.Effects).ToList();
        var ops = new Dictionary<string, object>();
        foreach (var g in allE.GroupBy(e => e.Class + "/" + e.Op).OrderBy(g => g.Key))
            ops[g.Key] = new Dictionary<string, object> { { "effects", g.Count() }, { "rites", g.Select(e => e.Rite.Id).Distinct().Count() }, { "applied", g.Count(e => e.Applied) }, { "resolved", g.Count(e => e.Resolved) } };
        d["effectsByOp"] = ops;
        d["hooks"] = new Dictionary<string, object> {
            { "hookConstants", rites.Rites.Sum(r => r.Hooks.Count) },
            { "ritesWithHooks", rites.Rites.Count(r => r.Hooks.Count > 0) },
            { "ritesWithoutHooks", rites.Rites.Count(r => r.Hooks.Count == 0) },
            { "hookNameDiffersFromRite", rites.Rites.Sum(r => r.Hooks.Count(h => h.Value != "Upgrade" + r.Type.Name.Replace("Upgrade", ""))) },
            { "hookedObjects", rites.Rites.SelectMany(r => r.Hooks.Select(h => h.Key.Id)).Distinct().Count() } };
        d["ritesFullyGeneric"] = rites.Rites.Count(r => r.Effects.All(e => e.Class == RiteClass.Hook && e.Op == RiteOp.HookFlag || e.Applied || e.Class == RiteClass.Variant || e.Class == RiteClass.Trigger));
        d["ritesFullyGenericNote"] = "every non-hook-flag constant is either applied generically ((a)/(e)), a variant ((b)) or a trigger/parameter ((c)); the hooked objects still need the code path that spawns the trigger or swaps the ability.";
        d["ritesWithBespokeConstants"] = rites.Rites.Count(r => r.Effects.Any(e => e.Op == RiteOp.Bespoke));
        d["bespokeConstantNames"] = allE.Where(e => e.Op == RiteOp.Bespoke).GroupBy(e => e.Source.Name).OrderByDescending(g => g.Count()).Take(60).ToDictionary(g => g.Key, g => (object)g.Count());
        d["unresolvedModifiers"] = allE.Where(e => e.Class == RiteClass.NumericModifier && !e.Resolved).Select(e => e.Rite.Name + "." + e.Source.Name + " (" + e.Note + ")").ToArray();
        d["appliedModifiers"] = allE.Where(e => (e.Class == RiteClass.NumericModifier || e.Class == RiteClass.Resource) && e.Applied).Select(e => e.Rite.Name + ": " + e).ToArray();
        d["variants"] = allE.Where(e => e.Class == RiteClass.Variant).Select(e => e.Rite.Name + ": " + e.Op + " " + (e.Rite.TypeRef("AbilityType") != null ? e.Rite.TypeRef("AbilityType").Name : "?") + " -> " + e.Target.Name + " slot " + SlotName(e.Slot) + " (" + e.Source.Name + ")").ToArray();
        d["triggers"] = allE.Where(e => e.Class == RiteClass.Trigger).Select(e => e.Rite.Name + ": " + e.Source.Name + " -> " + e.Target.Name +
            (e.Parameters.Count > 0 ? " [" + string.Join(", ", e.Parameters.Select(p => p.Name + "=" + p.Value)) + "]" : "") +
            (e.TriggeredModifiers.Count > 0 ? " mods{" + string.Join(", ", e.TriggeredModifiers.Select(m => m.TargetConst + " " + m.Value.ToString("R", Inv))) + "}" : "")).ToArray();
        // per-rite table
        d["perRite"] = rites.Rites.OrderBy(r => r.Champion).ThenBy(r => r.Type.Name).Select(r => (object)new Dictionary<string, object> {
            { "id", r.Type.Id }, { "name", r.Type.Name }, { "champion", r.Champion }, { "ability", r.Ability == null ? null : r.Ability.Name }, { "slot", SlotName(r.Slot) },
            { "category", r.Category >= 0 && r.Category < RiteCatalog.CategoryNames.Length ? RiteCatalog.CategoryNames[r.Category] : r.Category.ToString() },
            { "primary", Label(r.Primary) }, { "classes", r.Classes.Select(Label).OrderBy(x => x).ToArray() },
            { "hooks", r.Hooks.Select(h => h.Key.Name + "." + h.Value).ToArray() },
            { "effects", r.Effects.Where(e => e.Op != RiteOp.HookFlag).Select(e => e.ToString() + (e.Applied ? " [applied]" : "")).ToArray() } }).ToArray();
        Out.WriteLine("classification: " + string.Join(", ", multi.Select(k => k.Key + "=" + k.Value)) + " | primary " + string.Join(", ", primary.Select(k => k.Key + "=" + k.Value)));
        return d;
    }
    static string Label(RiteClass c) {
        switch (c) { case RiteClass.NumericModifier: return "a_numericModifier"; case RiteClass.Variant: return "b_variant"; case RiteClass.Trigger: return "c_trigger"; case RiteClass.Hook: return "d_hook"; default: return "e_resource"; }
    }
    static string SlotName(int s) { return s >= 0 && s < RiteCatalog.SlotNames.Length ? RiteCatalog.SlotNames[s] : (s == 999 ? "None" : s.ToString()); }

    // ------------------------------------------------------------------ 2. replay synced constants
    sealed class FieldStat { public int N, BaseOk, Explained, FalsePositive, Unexplained, NoLoadout, NameCollision, Varying, ModifiedAndMatched; public List<string> Samples = new List<string>(); public HashSet<string> Values = new HashSet<string>(); public HashSet<string> Rites = new HashSet<string>(); }

    static object ReplayCheck() {
        var files = Directory.GetFiles(RetailPaths.Replays, "*.clientreplay").OrderBy(x => x).Where(f => ReplayReader.ReadHeader(f).GameplayVersion == 410).ToList();
        var stats = new Dictionary<string, FieldStat>();
        var loadoutLog = new List<object>();
        int spawns = 0, spawnsWithLoadout = 0, compared = 0, characterTemplate = 0;
        var charTemplate = cat.Find("Character"); characterTemplate = charTemplate == null ? 0 : charTemplate.Id;
        foreach (var f in files) {
            var w = new ReplayWorld(f);
            var equipped = new Dictionary<int, int[]>();          // character index -> rites
            var recentSpawn = new Dictionary<long, int>();          // (owner index, type id) -> last spawn tick
            var seenLoadouts = new HashSet<string>();
            foreach (var t in w.Ticks()) {
                foreach (var e in w.OfType(RiteCatalog.BattleriteStateSystem)) {
                    GameObjectId ow = e.Get("Owner"); var items = e.GetItems("EquippedBattlerites");
                    if (items == null) continue;
                    var ids = items.Select(x => ((GameObjectTypeId)x).Id).ToArray();
                    equipped[(int)ow.Index] = ids;
                    var owner = w.Entity((int)ow.Index);
                    var key = Path.GetFileName(f) + ":" + ow.Index + ":" + string.Join(",", ids);
                    if (seenLoadouts.Add(key)) loadoutLog.Add(new Dictionary<string, object> { { "replay", Path.GetFileName(f) }, { "tick", t.Number }, { "owner", (int)ow.Index }, { "champion", owner == null ? null : owner.TypeName },
                        { "rites", ids.Select(i => { var r = rites.Info(i); return r == null ? i.ToString() : r.Type.Name; }).ToArray() } });
                }
                foreach (var e in t.Spawned) {
                    RetailType rt; if (!cat.TryGet(e.TypeId, out rt)) continue;
                    spawns++;
                    if (characterTemplate != 0 && rt.Is(characterTemplate)) continue;
                    int ownerIdx = OwnerIndex(w, e, equipped);
                    if (ownerIdx >= 0) recentSpawn[((long)ownerIdx << 32) | (uint)rt.Id] = t.Number;
                    int[] ids; equipped.TryGetValue(ownerIdx, out ids);
                    if (ids != null && ids.Length > 0) spawnsWithLoadout++;
                    var lo = new RiteLoadout(rites, ids ?? new int[0]);
                    var eff = lo.Effective(rt);
                    // triggered context: a trigger in the loadout spawns this type and the owner recently spawned an object of the rite's family
                    RiteEffect trig = lo.AllTriggers.FirstOrDefault(x => x.Target.Id == rt.Id && x.TriggeredModifiers.Count > 0 &&
                        rites.Info(x.Rite.Id).Targets.Any(tt => { int tick; return recentSpawn.TryGetValue(((long)ownerIdx << 32) | (uint)tt.Id, out tick) && t.Number - tick <= 90; }));
                    var effT = trig != null ? lo.EffectiveTriggered(rt, trig) : null;
                    for (int i = 0; i < e.Schema.Fields.Length; i++) {
                        var fd = e.Schema.Fields[i];
                        if (fd.ValueType != GameValueType.Float || fd.Name == null || !e.Seen[i]) continue;
                        RetailConst c; if (!rt.TryConst(fd.Name, out c) || c.ValueType != "Float") continue;
                        compared++;
                        float obs = e.Values[i];
                        double off = fd.Name == "Range" && rt.HasConst("SpawnOffset") ? -rt.Vector2("SpawnOffset").Y : 0;
                        double basev = RetailValue.Float(c.Value) + off;
                        var use = effT ?? eff;
                        double pred = use.SingleExact(fd.Name, (float)off);
                        bool modified = use.IsModified(fd.Name);
                        var key = rt.Name + "." + fd.Name;
                        FieldStat s; if (!stats.TryGetValue(key, out s)) stats[key] = s = new FieldStat();
                        s.N++; s.Values.Add(obs.ToString("R", Inv));
                        bool baseOk = Match(obs, basev, fd), predOk = Match(obs, pred, fd);
                        if (modified) foreach (var m in use.On(fd.Name)) s.Rites.Add(m.Rite.Name + "." + m.Source.Name);
                        if (baseOk && predOk) { s.BaseOk++; if (modified) { s.ModifiedAndMatched++; if (s.Samples.Count < 4) s.Samples.Add("modifiers cancel obs " + R(obs) + " pred " + R(pred) + (trig != null ? " (triggered by " + trig.Rite.Name + ")" : "") + " via " + string.Join("+", use.On(fd.Name).Select(m => m.Rite.Name + "." + m.Source.Name))); } }
                        else if (!baseOk && predOk) { s.Explained++; if (s.Samples.Count < 4) s.Samples.Add("explained obs " + R(obs) + " base " + R(basev) + " pred " + R(pred) + (trig != null ? " (triggered by " + trig.Rite.Name + ")" : "") + " via " + string.Join("+", use.On(fd.Name).Select(m => m.Rite.Name + "." + m.Source.Name))); }
                        else if (baseOk && !predOk) { s.FalsePositive++; if (s.Samples.Count < 4) s.Samples.Add("falsePositive obs " + R(obs) + " pred " + R(pred) + " via " + string.Join("+", use.On(fd.Name).Select(m => m.Rite.Name + "." + m.Source.Name))); }
                        else {
                            s.Unexplained++;
                            if (ids == null || ids.Length == 0) s.NoLoadout++;
                            else if (rt.Is(ThrowTemplate) && fd.Name == "Duration") s.NameCollision++;
                            if (s.Samples.Count < 4) s.Samples.Add("unexplained obs " + R(obs) + " base " + R(basev) + " pred " + R(pred) + " precision " + fd.Precision + " rites " + (ids == null ? "?" : string.Join(",", ids.Select(x => { var r = rites.Info(x); return r == null ? x.ToString() : r.Type.Name; }))));
                        }
                    }
                }
            }
            Out.WriteLine("replay " + Path.GetFileName(f) + " loadouts " + equipped.Count);
        }
        // a field is "varying" (runtime-derived, not a constant) when one type shows several values in unexplained rows
        foreach (var s in stats.Values) if (s.Unexplained > s.NoLoadout + s.NameCollision && s.Values.Count > 2) s.Varying = s.Unexplained - s.NoLoadout - s.NameCollision;
        var d = new Dictionary<string, object>();
        d["replays"] = files.Select(Path.GetFileName).ToArray();
        d["method"] = "Every spawned non-Character entity; every Float state present in its spawn entry whose name is a Float constant of its type. base = constant (Range: C.Range - SpawnOffset.y); predicted = RiteLoadout(owner's EquippedBattlerites at spawn).Effective(type) (Range: Derived). Owner = Owner/OriginalOwner chain to a champion with a BattleriteStateSystem. Tolerance = half a unit of the field precision. 'triggered' = loadout trigger with own modifiers whose rite family object was spawned by the same owner within 90 ticks.";
        d["spawns"] = spawns; d["spawnsWithLoadout"] = spawnsWithLoadout; d["valuesCompared"] = compared;
        d["totals"] = new Dictionary<string, object> {
            { "baseAndPredictedMatch", stats.Values.Sum(s => s.BaseOk) },
            { "explainedByRites", stats.Values.Sum(s => s.Explained) },
            { "falsePositives", stats.Values.Sum(s => s.FalsePositive) },
            { "unexplained", stats.Values.Sum(s => s.Unexplained) },
            { "predictedWithModifiersThatCancel", stats.Values.Sum(s => s.ModifiedAndMatched) },
            { "unexplained_noLoadout", stats.Values.Sum(s => s.NoLoadout) },
            { "unexplained_throwDurationIsFlightTime", stats.Values.Sum(s => s.NameCollision) },
            { "unexplained_runtimeVarying", stats.Values.Sum(s => s.Varying) },
            { "unexplained_other", stats.Values.Sum(s => s.Unexplained - s.NoLoadout - s.NameCollision - s.Varying) } };
        d["unexplainedNotes"] = new Dictionary<string, object> {
            { "noLoadout", "owner has no BattleriteStateSystem (training dummies: MaxRecoveryHealth 60/500 vs 75 is a mode setting, not a rite)" },
            { "throwDurationIsFlightTime", "Throw objects sync Duration = flight time (SheepTrick TimeUntilHitMin/Max 0.9); the Duration constant (2.2) is the polymorph length. Name collision, not a rite." },
            { "runtimeVarying", "field takes several values for one type and loadout (Intervene / SpiritGuideRecastMoveBuff travel durations depend on distance): computed at runtime, not a constant." } };
        d["fieldsTouchedByRites"] = stats.Where(k => k.Value.Explained + k.Value.FalsePositive > 0 || k.Value.Rites.Count > 0).ToDictionary(k => k.Key, k => (object)FieldJson(k.Value));
        d["fieldsUnexplained"] = stats.Where(k => k.Value.Unexplained > 0).ToDictionary(k => k.Key, k => (object)FieldJson(k.Value));
        d["fieldsAllMatch"] = stats.Count(k => k.Value.BaseOk == k.Value.N);
        d["loadouts"] = loadoutLog;
        var tot = (Dictionary<string, object>)d["totals"];
        Out.WriteLine("synced constants: " + string.Join(", ", tot.Select(k => k.Key + "=" + k.Value)));
        return d;
    }
    static Dictionary<string, object> FieldJson(FieldStat s) {
        return new Dictionary<string, object> { { "n", s.N }, { "baseOk", s.BaseOk }, { "explained", s.Explained }, { "falsePositive", s.FalsePositive }, { "unexplained", s.Unexplained },
            { "modifiedAndMatched", s.ModifiedAndMatched }, { "noLoadout", s.NoLoadout }, { "throwDurationIsFlightTime", s.NameCollision }, { "runtimeVarying", s.Varying }, { "distinctValues", s.Values.Count }, { "modifiers", s.Rites.ToArray() }, { "samples", s.Samples.ToArray() } };
    }
    const int ThrowTemplate = 497338452;
    // Equal at wire precision: rounded, or truncated after float32 conversion (retail truncates on write: 2.1f -> 2.09, 0.2f -> 0.19).
    static bool Match(float obs, double v, FieldDescriptor fd) {
        if (Math.Abs(obs - v) <= Tol(fd)) return true;
        if (fd.Precision <= 0) return false;
        double sc = Math.Pow(10, fd.Precision);
        double tr = Math.Floor((double)(float)v * sc) / sc;
        return Math.Abs(obs - tr) <= 1e-4;
    }
    static double Tol(FieldDescriptor fd) { return fd.Precision > 0 ? 0.5 * Math.Pow(10, -fd.Precision) + 1e-4 : 1e-3; }
    static string R(double v) { return Math.Round(v, 4).ToString("R", Inv); }

    static int OwnerIndex(ReplayWorld w, EntityState e, Dictionary<int, int[]> equipped) {
        var cur = e;
        for (int hop = 0; hop < 5 && cur != null; hop++) {
            if (equipped.ContainsKey(cur.Index) && hop > 0) return cur.Index;
            EntityState next = null;
            foreach (var n in new[] { "Owner", "OriginalOwner" }) {
                if (!cur.Has(n) || cur.Schema.Field(n).ValueType != GameValueType.GameObjectId) continue;
                GameObjectId id = cur.Get(n); if (id.Index == 0 && id.Generation == 0) continue;
                if (equipped.ContainsKey((int)id.Index)) return (int)id.Index;
                next = next ?? w.Entity((int)id.Index);
            }
            cur = next;
        }
        return -1;
    }

    // ------------------------------------------------------------------ 3. releases: cooldown / charges / energy / variants
    sealed class Rel { public string Rec; public int Owner, Tick, Champion, Ability; public int[] Rites; }

    static object ReleaseChecks(JavaScriptSerializer js, string path) {
        var root = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(path));
        var rels = new List<Rel>();
        foreach (Dictionary<string, object> rec in (object[])root["recordings"]) {
            var name = (string)rec["recording"];
            foreach (Dictionary<string, object> x in (object[])rec["releases"]) {
                var owner = (object[])x["owner"];
                rels.Add(new Rel { Rec = name, Owner = Convert.ToInt32(owner[0]), Tick = Convert.ToInt32(x["tick"]), Champion = Convert.ToInt32(x["champion"]), Ability = Convert.ToInt32(x["ability"]),
                    Rites = ((object[])x["equippedBattlerites"]).Select(Convert.ToInt32).ToArray() });
            }
        }
        var d = new Dictionary<string, object>();
        d["releases"] = rels.Count; d["releasesWithRites"] = rels.Count(r => r.Rites.Length > 0);
        d["cooldown"] = CooldownCheck(rels);
        d["charges"] = ChargeCheck(rels);
        d["energy"] = EnergyCheck(rels);
        d["variants"] = VariantCheck(rels);
        return d;
    }

    static string RiteNames(int[] ids) { return string.Join(",", ids.Select(i => { var r = rites.Info(i); return r == null ? i.ToString() : r.Type.Name.Replace("Upgrade", ""); })); }
    static string AbName(int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // Same-ability release-to-release gaps vs ceil(30*Cooldown)-6 (the cast gate's tightest residual). Charged abilities excluded.
    static object CooldownCheck(List<Rel> rels) {
        const int Slack = 6;
        var groups = rels.GroupBy(r => r.Rec + "|" + r.Owner + "|" + r.Ability);
        int gaps = 0, okBase = 0, explained = 0, explainedGrant = 0, plausible = 0, unexplained = 0;
        var rows = new List<object>(); var perAbility = new Dictionary<string, int[]>();
        foreach (var g in groups) {
            var list = g.OrderBy(r => r.Tick).ToList();
            RetailType ab; if (!cat.TryGet(list[0].Ability, out ab)) continue;
            if (ab.Int("MaxCharges") > 0 || ab.HasConst("LevelBasedCooldown") && ab.List("LevelBasedCooldown") != null && ab.List("LevelBasedCooldown").Count > 0) continue;
            double cd = ab.Float("Cooldown"); if (cd < 1.5) continue;
            for (int i = 1; i < list.Count; i++) {
                var lo = new RiteLoadout(rites, list[i - 1].Rites);
                double ecd = lo.Effective(ab).Float("Cooldown", cd);
                int gap = list[i].Tick - list[i - 1].Tick;
                int bBase = (int)Math.Ceiling(30 * cd - 1e-9) - Slack, bEff = (int)Math.Ceiling(30 * ecd - 1e-9) - Slack;
                gaps++;
                int[] pa; if (!perAbility.TryGetValue(ab.Name, out pa)) perAbility[ab.Name] = pa = new int[6];
                pa[0]++;
                double cond = ecd + lo.ConditionalCooldown(ab.Id).Sum(e => e.Value);
                int bCond = (int)Math.Ceiling(30 * cond - 1e-9) - Slack;
                var grants = lo.Grants(ab.Id).ToList();
                // a grant explains the short gap only when the granting rite's own ability was released by this owner shortly before
                var cur = list[i];
                var grantBy = grants.FirstOrDefault(e => { var gi = rites.Info(e.Rite.Id); if (gi == null || gi.Ability == null) return false; var stem = gi.Ability.Name.Replace("Ability", "");
                    return rels.Any(o => o.Rec == cur.Rec && o.Owner == cur.Owner && o.Tick <= cur.Tick && o.Tick >= cur.Tick - 90 && o.Ability != ab.Id && AbName(o.Ability).StartsWith(stem)); });
                if (gap >= bBase) { okBase++; pa[1]++; }
                else if (gap >= bEff) { explained++; pa[2]++; if (rows.Count < 400) rows.Add(Row("explained(static cooldown rite)", cur, ab, cd, ecd, gap)); }
                else if (grantBy != null) { explainedGrant++; pa[2]++; if (rows.Count < 400) rows.Add(Row("explained(rite grant " + grantBy.Rite.Name + "." + grantBy.Source.Name + ")", cur, ab, cd, ecd, gap)); }
                else if (gap >= bCond) { plausible++; pa[5]++; if (rows.Count < 400) rows.Add(Row("plausible(conditional " + string.Join("+", lo.ConditionalCooldown(ab.Id).Select(e => e.Rite.Name + "." + e.Source.Name + " " + R(e.Value))) + ")", cur, ab, cd, cond, gap)); }
                else { unexplained++; pa[3]++; if (rows.Count < 400) rows.Add(Row("unexplained", cur, ab, cd, ecd, gap)); }
                if (ecd < cd) pa[4]++;
            }
        }
        return new Dictionary<string, object> {
            { "method", "Consecutive releases of the same ability id by one owner (charged and LevelBasedCooldown abilities excluded, Cooldown >= 1.5 s). Violation when gap < ceil(30*Cooldown) - 6 ticks (the cast gate's tightest residual). Explained when gap >= ceil(30*EffectiveCooldown) - 6 with the caster's equipped rites (UpgradeCooldownReduction / CooldownReduction / *CooldownIncrease applied by RiteLoadout)." },
            { "gaps", gaps }, { "withinBaseBound", okBase }, { "violationsExplainedByStaticCooldownRite", explained }, { "violationsExplainedByRiteGrant", explainedGrant },
            { "violationsPlausibleConditionalRite", plausible }, { "violationsUnexplained", unexplained },
            { "perAbility", perAbility.Where(k => k.Value[2] + k.Value[3] + k.Value[4] + k.Value[5] > 0).OrderBy(k => k.Key).ToDictionary(k => k.Key, k => (object)new Dictionary<string, object> { { "gaps", k.Value[0] }, { "ok", k.Value[1] }, { "explained", k.Value[2] }, { "plausibleConditional", k.Value[5] }, { "unexplained", k.Value[3] }, { "gapsWithRiteReducedCooldown", k.Value[4] } }) },
            { "violations", rows.ToArray() } };
    }
    static object Row(string verdict, Rel r, RetailType ab, double cd, double ecd, int gap) {
        return verdict + " " + r.Rec + " owner " + r.Owner + " " + ab.Name + " tick " + r.Tick + " gap " + gap + " ticks; 30*Cooldown base " + R(30 * cd) + " rite-adjusted " + R(30 * ecd) + "; rites " + RiteNames(r.Rites);
    }

    // Charges: the minimum span of MaxCharges+1 consecutive releases must be >= one recharge period.
    static object ChargeCheck(List<Rel> rels) {
        var rows = new Dictionary<string, object>();
        foreach (var g in rels.GroupBy(r => r.Ability)) {
            RetailType ab; if (!cat.TryGet(g.Key, out ab) || ab.Int("MaxCharges") <= 0) continue;
            double cd = ab.Float("Cooldown"); int baseMax = ab.Int("MaxCharges");
            var per = new List<object>(); double worst = double.MaxValue; var riteSets = new HashSet<string>(); int effectiveChanges = 0;
            foreach (var o in g.GroupBy(r => r.Rec + "|" + r.Owner)) {
                var list = o.OrderBy(r => r.Tick).ToList();
                var lo = new RiteLoadout(rites, list.Last().Rites);
                var eff = lo.Effective(ab);
                int m = eff.Int("MaxCharges", baseMax); double ecd = eff.Float("Cooldown", cd);
                if (m != baseMax || Math.Abs(ecd - cd) > 1e-9) effectiveChanges++;
                int minSpan = int.MaxValue;
                for (int i = 0; i + m < list.Count; i++) minSpan = Math.Min(minSpan, list[i + m].Tick - list[i].Tick);
                if (minSpan == int.MaxValue) continue;
                double ratio = minSpan / (30 * ecd); worst = Math.Min(worst, ratio);
                var rel = lo.Rites.Where(r => r.Ability != null && r.Ability.Id == ab.Id || r.Effects.Any(e => e.Target != null && e.Target.Id == ab.Id)).Select(r => r.Type.Name + "{" + string.Join("; ", r.Effects.Where(e => e.Op != RiteOp.HookFlag).Select(e => e.ToString())) + "}").ToArray();
                riteSets.Add(rel.Length == 0 ? "(none targeting " + ab.Name + ")" : string.Join(" ", rel));
                per.Add(o.Key + " casts " + list.Count + " maxCharges " + m + " minSpan(" + (m + 1) + " casts) " + minSpan + " ticks = " + R(ratio) + " x 30*Cooldown(" + R(ecd) + ")");
            }
            if (per.Count == 0) continue;
            rows[ab.Name] = new Dictionary<string, object> { { "cooldown", cd }, { "maxCharges", baseMax }, { "worstRatio", R(worst) }, { "explainedByRites", worst >= 0.97 }, { "ownersWithRiteChangedChargesOrCooldown", effectiveChanges }, { "equippedRitesTargetingAbility", riteSets.ToArray() }, { "owners", per.ToArray() } };
        }
        return new Dictionary<string, object> {
            { "method", "Per owner, minimum tick span of MaxCharges+1 consecutive releases (one charge must recharge in between) over 30*EffectiveCooldown. A ratio < 1 means a charge came back faster than Cooldown." },
            { "abilities", rows } };
    }

    static object EnergyCheck(List<Rel> rels) {
        var d = new Dictionary<string, object>();
        var astral = cat.Find("AstralBeamAbility"); var buff = astral == null ? null : astral.TypeRef("CastObject");
        var owners = rels.Where(r => astral != null && r.Ability == astral.Id).GroupBy(r => r.Rec + "|" + r.Owner).Select(g => g.Key + " rites " + RiteNames(g.Last().Rites)).ToArray();
        d["AstralBeam"] = new Dictionary<string, object> {
            { "abilityEnergyCost", astral == null ? 0 : astral.Float("EnergyCost") }, { "abilitySubtractEnergy", astral != null && astral.Bool("SubtractEnergy", true) },
            { "castObject", buff == null ? null : buff.Name }, { "castObjectInitialEnergyCost", buff == null ? 0 : buff.Float("InitialEnergyCost") }, { "castObjectEnergyCost", buff == null ? 0 : buff.Float("EnergyCost") },
            { "casters", owners },
            { "ritesWithEnergyEffectOnAstralBeam", rites.Rites.Where(r => r.Ability != null && astral != null && r.Ability.Id == astral.Id && r.Effects.Any(e => e.Op == RiteOp.Energy)).Select(r => r.Type.Name).ToArray() },
            { "verdict", "not a rite: AstralBeamAbility has SubtractEnergy=False, so the 100 EnergyCost is only the gate; the channel buff AstralBeamBuff charges InitialEnergyCost 25 on release (observed -25 in 17/17) and EnergyCost 75 over its Duration. Explained by data, not by battlerites." } };
        // all energy-type rite effects (bespoke) for reference
        d["energyRites"] = rites.Rites.SelectMany(r => r.Effects.Where(e => e.Op == RiteOp.Energy).Select(e => r.Type.Name + "." + e.Source.Name + "=" + e.Source.Value)).ToArray();
        return d;
    }

    // Variants: releases of an ability that only a rite makes castable must have that rite equipped; replaced abilities must not be cast.
    static object VariantCheck(List<Rel> rels) {
        var variantOf = new Dictionary<int, List<RiteEffect>>();
        foreach (var r in rites.Rites) foreach (var e in r.Effects) if (e.Class == RiteClass.Variant) {
            List<RiteEffect> l; if (!variantOf.TryGetValue(e.Target.Id, out l)) variantOf[e.Target.Id] = l = new List<RiteEffect>(); l.Add(e);
        }
        // abilities reachable without rites: anything a champion casts in a release with no variant rite equipped is "kit"; use data: Character AbilityN constants + chains + EX
        var kit = new HashSet<int>();
        foreach (var ch in rels.Select(r => r.Champion).Distinct()) {
            RetailType ct; if (!cat.TryGet(ch, out ct)) continue;
            var stack = new Stack<RetailType>();
            foreach (var c in ct.Consts.Values) if (c.ValueType == "GameObjectTypeId") { RetailType x; int v = RetailValue.TypeId(c.Value); if (v != 0 && cat.TryGet(v, out x) && x.Is(RiteCatalog.AbilityTemplate)) stack.Push(x); }
            while (stack.Count > 0) { var x = stack.Pop(); if (!kit.Add(x.Id)) continue; foreach (var n in new[] { "AbilityNext", "EXAbility" }) { var y = x.TypeRef(n); if (y != null) stack.Push(y); } }
        }
        int variantCasts = 0, explained = 0, unexplainedKit = 0, unexplained = 0, replacedBaseCasts = 0;
        var perAbility = new Dictionary<string, int[]>(); var samples = new List<string>(); var contradictions = new List<string>();
        foreach (var r in rels) {
            List<RiteEffect> vs;
            if (variantOf.TryGetValue(r.Ability, out vs)) {
                variantCasts++;
                int[] pa; var key = AbName(r.Ability); if (!perAbility.TryGetValue(key, out pa)) perAbility[key] = pa = new int[3];
                pa[0]++;
                if (vs.Any(e => r.Rites.Contains(e.Rite.Id))) { explained++; pa[1]++; }
                else if (kit.Contains(r.Ability)) { unexplainedKit++; pa[2]++; }
                else { unexplained++; pa[2]++; if (samples.Count < 40) samples.Add(r.Rec + " owner " + r.Owner + " tick " + r.Tick + " " + key + " needs " + string.Join("|", vs.Select(e => e.Rite.Name)) + " has " + RiteNames(r.Rites)); }
            }
            // a replace-variant equipped but the replaced kit ability is still released
            var lo = new RiteLoadout(rites, r.Rites);
            int res = lo.ResolveAbility(r.Ability);
            if (res != r.Ability) { replacedBaseCasts++; if (contradictions.Count < 40) contradictions.Add(r.Rec + " owner " + r.Owner + " tick " + r.Tick + " cast " + AbName(r.Ability) + " but loadout replaces it with " + AbName(res)); }
        }
        return new Dictionary<string, object> {
            { "method", "Variant abilities = GameObjectTypeId rite constants pointing at another Ability. A release of such an ability is explained when a rite that names it is equipped; 'kit' = also reachable from the Character's own ability constants/AbilityNext/EXAbility. A release of an ability that an equipped replace-variant swaps out is a contradiction." },
            { "variantAbilityReleases", variantCasts }, { "explainedByEquippedRite", explained }, { "unexplainedButKitAbility", unexplainedKit }, { "unexplained", unexplained },
            { "replacedAbilityStillCast", replacedBaseCasts },
            { "perAbility", perAbility.OrderBy(k => k.Key).ToDictionary(k => k.Key, k => (object)new Dictionary<string, object> { { "releases", k.Value[0] }, { "explained", k.Value[1] }, { "notExplained", k.Value[2] } }) },
            { "unexplainedSamples", samples.ToArray() }, { "contradictionSamples", contradictions.ToArray() } };
    }

    static object Summary(Dictionary<string, object> res) {
        var cls = (Dictionary<string, object>)res["classification"];
        var sc = (Dictionary<string, object>)((Dictionary<string, object>)res["syncedConstants"])["totals"];
        var rel = (Dictionary<string, object>)res["releases"];
        var cd = (Dictionary<string, object>)rel["cooldown"]; var va = (Dictionary<string, object>)rel["variants"];
        return new Dictionary<string, object> {
            { "rites", cls["rites"] }, { "primaryClass", cls["ritesPerClass_primary"] }, { "multiLabel", cls["ritesPerClass_multiLabel"] },
            { "syncedConstants", sc },
            { "cooldownGaps", new Dictionary<string, object> { { "gaps", cd["gaps"] }, { "ok", cd["withinBaseBound"] }, { "explainedStatic", cd["violationsExplainedByStaticCooldownRite"] }, { "explainedGrant", cd["violationsExplainedByRiteGrant"] }, { "plausibleConditional", cd["violationsPlausibleConditionalRite"] }, { "unexplained", cd["violationsUnexplained"] } } },
            { "variantReleases", new Dictionary<string, object> { { "n", va["variantAbilityReleases"] }, { "explained", va["explainedByEquippedRite"] }, { "kit", va["unexplainedButKitAbility"] }, { "unexplained", va["unexplained"] }, { "replacedStillCast", va["replacedAbilityStillCast"] } } } };
    }

    // ------------------------------------------------------------------ JSON
    static string Json(object o) { var sb = new StringBuilder(); W(sb, o, 0); return sb.ToString(); }
    static void W(StringBuilder sb, object o, int ind) {
        string pad = new string(' ', ind * 2), pad1 = new string(' ', ind * 2 + 2);
        if (o == null) { sb.Append("null"); return; }
        if (o is string) { Str(sb, (string)o); return; }
        if (o is bool) { sb.Append((bool)o ? "true" : "false"); return; }
        if (o is int || o is long) { sb.Append(Convert.ToString(o, Inv)); return; }
        if (o is double || o is float) { double v = Convert.ToDouble(o); sb.Append(double.IsNaN(v) || double.IsInfinity(v) ? "null" : v.ToString("R", Inv)); return; }
        var dict = o as System.Collections.IDictionary;
        if (dict != null) {
            if (dict.Count == 0) { sb.Append("{}"); return; }
            sb.Append("{\n"); bool first = true;
            foreach (System.Collections.DictionaryEntry kv in dict) { if (!first) sb.Append(",\n"); first = false; sb.Append(pad1); Str(sb, Convert.ToString(kv.Key, Inv)); sb.Append(": "); W(sb, kv.Value, ind + 1); }
            sb.Append("\n").Append(pad).Append("}"); return;
        }
        var en = o as System.Collections.IEnumerable;
        if (en != null) {
            var items = en.Cast<object>().ToList();
            if (items.Count == 0) { sb.Append("[]"); return; }
            bool scalar = items.All(x => !(x is System.Collections.IDictionary) && (x is string || !(x is System.Collections.IEnumerable)));
            if (scalar && items.All(x => !(x is string) || ((string)x).Length < 40) && items.Count <= 12) { sb.Append("["); for (int i = 0; i < items.Count; i++) { if (i > 0) sb.Append(", "); W(sb, items[i], ind + 1); } sb.Append("]"); return; }
            sb.Append("[\n");
            for (int i = 0; i < items.Count; i++) { if (i > 0) sb.Append(",\n"); sb.Append(pad1); W(sb, items[i], ind + 1); }
            sb.Append("\n").Append(pad).Append("]"); return;
        }
        Str(sb, o.ToString());
    }
    static void Str(StringBuilder sb, string s) {
        sb.Append('"');
        foreach (var c in s) { if (c == '"' || c == '\\') sb.Append('\\').Append(c); else if (c < 32) sb.Append(' '); else sb.Append(c); }
        sb.Append('"');
    }
}
