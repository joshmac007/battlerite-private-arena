// Knockback rule gate (part of MovementGate.exe): joins every v410 Knockback-family spawn to its source object and scores
// KnockbackRules.For / Plan. Recall: observed knockbacks the rule predicts (type, duration, target position). Precision:
// enemy hits by tracked projectiles / melee / throws / areas that the rule says knock back, vs observed spawns.
// Inputs: outputs/Data host - v410 {movement,projectile,melee throw area} tracks.jsonl, NetworkStructure.bin (wire type index).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Components;
using DataHost.Movement;
using MathCore;

static class KnockbackGate
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    sealed class Src
    {
        public char Kind; public string Rec, Name; public int TypeId, S, Ability; public int? E, Owner; public RetailType Type;
        public Dictionary<string, object> Spawn, Removal; public List<KeyValuePair<int, Dictionary<string, object>>> Updates = new List<KeyValuePair<int, Dictionary<string, object>>>();
        public int SpawnMs; public int? Team;
        public Dictionary<int, Dictionary<int, object[]>> Chars = new Dictionary<int, Dictionary<int, object[]>>(); public Dictionary<int, int?> CharTeam = new Dictionary<int, int?>();
        public object Latest(string f, int tick)
        {
            object v = null; object o; if (Spawn != null && Spawn.TryGetValue(f, out o)) v = o;
            foreach (var u in Updates) { if (u.Key > tick) break; if (u.Value.TryGetValue(f, out o)) v = o; }
            return v;
        }
        public List<KeyValuePair<int, int>> Hits()
        {
            var res = new List<KeyValuePair<int, int>>(); var seen = new HashSet<int>();
            object t;
            if (Kind == 'P' && Removal != null && Removal.TryGetValue("Target", out t) && t is object[] && E.HasValue) { int e = Convert.ToInt32(((object[])t)[0]); seen.Add(e); res.Add(new KeyValuePair<int, int>(e, E.Value)); }
            Action<object, int> scan = (v, tick) =>
            {
                var a = v as object[]; if (a == null) return;
                for (int i = 0; i + 1 < a.Length; i += 2) { int e = Convert.ToInt32(a[i]); if (seen.Add(e)) res.Add(new KeyValuePair<int, int>(e, tick)); }
            };
            object sv; if (Spawn != null && Spawn.TryGetValue("TargetsHit", out sv)) scan(sv, S);
            foreach (var u in Updates) foreach (var f in new[] { "Targets", "TargetsHit" }) { object v; if (u.Value.TryGetValue(f, out v)) scan(v, u.Key); }
            return res;
        }
    }
    sealed class Kb
    {
        public string Rec, Name; public int TypeId, S, Ability, Owner, Target; public double Dur; public Vector2 TP;
        public Dictionary<int, Dictionary<string, object>> T = new Dictionary<int, Dictionary<string, object>>(), O = new Dictionary<int, Dictionary<string, object>>();
    }

    static double D(object o) { return Convert.ToDouble(o, Inv); }
    static Vector2? Vec(object o) { var a = o as object[]; return a != null && a.Length >= 2 && a[0] != null && a[1] != null ? (Vector2?)V2.Make(D(a[0]), D(a[1])) : null; }
    static Vector2? Pos(Dictionary<string, object> p) { object x, y; return p != null && p.TryGetValue("x", out x) && x != null && p.TryGetValue("y", out y) && y != null ? (Vector2?)V2.Make(D(x), D(y)) : null; }
    static Vector2? PVec(Dictionary<string, object> p, string k) { object o; return p != null && p.TryGetValue(k, out o) ? Vec(o) : null; }
    static double? PNum(Dictionary<string, object> p, string k) { object o; return p != null && p.TryGetValue(k, out o) && o != null && !(o is object[]) && !(o is bool) && !(o is string) ? (double?)D(o) : null; }
    static int? Ent(object o) { var a = o as object[]; return a != null && a.Length >= 1 ? (int?)Convert.ToInt32(a[0]) : null; }

    static List<int> WireTypes(string networkStructure)
    {
        var data = File.ReadAllBytes(networkStructure); var ids = new List<int>(); int off = 8, n = BitConverter.ToInt32(data, 4);
        for (int i = 0; i < n; i++) { int bits = BitConverter.ToInt32(data, off), id = BitConverter.ToInt32(data, off + 4); ids.Add(id); off += 4 + (bits + 7) / 8; }
        var res = new List<int> { 0 }; res.AddRange(ids.OrderBy(x => x >= 1937802501 && x <= 1937802531 ? 1 : 0).ThenBy(x => x)); return res;
    }

    static Dictionary<int, Dictionary<string, object>> Track(object o)
    {
        var res = new Dictionary<int, Dictionary<string, object>>(); var a = o as object[]; if (a == null) return res;
        foreach (Dictionary<string, object> p in a) res[Convert.ToInt32(p["t"])] = p; return res;
    }
    static Dictionary<string, object> At(Dictionary<int, Dictionary<string, object>> tr, int t) { Dictionary<string, object> p; return tr.TryGetValue(t, out p) ? p : null; }
    /// <summary>Last value of a state at or before tick t (entries are sparse).</summary>
    static object Held(Dictionary<int, Dictionary<string, object>> tr, int t, string k)
    {
        for (int i = t; i >= t - 40; i--) { var p = At(tr, i); object o; if (p != null && p.TryGetValue(k, out o) && o != null) return o; }
        return null;
    }

    public static Dictionary<string, object> Run(RetailCatalog cat, string outputs, string root, JavaScriptSerializer js, TextWriter log)
    {
        var types = WireTypes(Path.Combine(root, @"Battlerite\NetworkStructure.bin"));
        Func<int, RetailType> wire = i => { RetailType t; return i > 0 && i < types.Count && cat.TryGet(types[i], out t) ? t : null; };
        var kbs = new List<Kb>(); var srcs = new List<Src>();
        Func<Dictionary<string, object>, string, int?> entOf = (r, k) => { object o; return r.TryGetValue(k, out o) ? Ent(o) : null; };
        // movement tracks: knockbacks + dashes/travels (sources such as MoltenFist, ThunderClap)
        foreach (var line in File.ReadLines(Path.Combine(outputs, "Data host - v410 movement tracks.jsonl")))
        {
            var r = (Dictionary<string, object>)js.DeserializeObject(line);
            var tmpl = ((object[])r["templates"]).Cast<string>().ToList(); var ss = (Dictionary<string, object>)r["spawnState"];
            if (tmpl.Contains("Knockback") || tmpl.Contains("KnockbackWallEffect"))
            {
                var k = new Kb { Rec = (string)r["recording"], Name = (string)r["objectName"], TypeId = Convert.ToInt32(r["objectTypeId"]), S = Convert.ToInt32(r["spawnTick"]),
                                 Ability = ss.ContainsKey("AbilityType") ? Convert.ToInt32(ss["AbilityType"]) : 0, Owner = entOf(r, "owner") ?? -1, Target = entOf(r, "target") ?? -1,
                                 Dur = PNum(ss, "Duration") ?? 0, TP = PVec(ss, "TargetPosition") ?? default(Vector2) };
                object tt, ot; r.TryGetValue("targetTrack", out tt); r.TryGetValue("ownerTrack", out ot); k.T = Track(tt); k.O = Track(ot);
                kbs.Add(k);
            }
            else srcs.Add(MakeSrc('D', r, cat));
        }
        foreach (var pair in new[] { new KeyValuePair<char, string>('P', "projectile"), new KeyValuePair<char, string>('M', "melee throw area") })
            foreach (var line in File.ReadLines(Path.Combine(outputs, "Data host - v410 " + pair.Value + " tracks.jsonl")))
                srcs.Add(MakeSrc(pair.Key, (Dictionary<string, object>)js.DeserializeObject(line), cat));
        log.WriteLine("knockbackRules: " + kbs.Count + " knockbacks, " + srcs.Count + " source objects");
        var byKey = srcs.Where(s => s.Owner.HasValue).GroupBy(s => s.Rec + "/" + s.Owner + "/" + s.Ability).ToDictionary(g => g.Key, g => g.ToList());

        // ---------------------------------------------------------------- recall over observed knockbacks
        var rows = new List<Dictionary<string, object>>();
        var perSource = new Dictionary<string, Dictionary<string, int>>();
        var err = new Dictionary<string, List<double>>();
        int predicted = 0, typeOk = 0, durOk = 0, tpOk10 = 0, tpOk5 = 0, modeled = 0, beforePred = 0, beforeTp10 = 0;
        var missing = new Dictionary<string, int>();
        foreach (var k in kbs)
        {
            var kbType = cat.TryGet(k.TypeId, out RetailType kt) ? kt : null;
            Src src = null; KnockbackSpec spec = null; string via = "none";
            List<Src> cands; byKey.TryGetValue(k.Rec + "/" + k.Owner + "/" + k.Ability, out cands);
            if (cands != null)
            {
                var alive = cands.Where(s => s.S <= k.S && (!s.E.HasValue || s.E.Value >= k.S - 1)).ToList();
                var good = alive.Where(s => { var sp = KnockbackRules.For(s.Type); return sp != null && sp.Type.Id == k.TypeId; }).ToList();
                src = good.FirstOrDefault(s => s.Hits().Any(h => h.Key == k.Target && h.Value >= k.S - 3 && h.Value <= k.S + 1)) ?? good.FirstOrDefault();
                if (src != null) { spec = KnockbackRules.For(src.Type); via = "track:" + src.Kind; }
                // the base spec does not fit: a conditional variant (owner buff such as SpringBuff, target buff such as Static)
                if (spec == null || !DurFits(spec, k))
                    foreach (var s in alive.Where(x => x.Type != null))
                    {
                        var v = KnockbackRules.Variants(s.Type).FirstOrDefault(x => x.Type.Id == k.TypeId && DurFits(x, k));
                        if (v != null) { src = s; spec = v; via = "track:" + s.Kind + " variant " + v.Condition; break; }
                    }
            }
            if (spec == null)
            {   // ability reachability: objects / buffs named by the ability whose rule spawns this knockback type
                var ab = wire(k.Ability);
                if (ab != null)
                {
                    var found = new List<KnockbackSpec>();
                    foreach (var t in Reach(ab, 3)) { var sp = KnockbackRules.For(t); if (sp != null && sp.Type.Id == k.TypeId && !found.Contains(sp)) found.Add(sp); }
                    spec = found.FirstOrDefault(sp => sp.DurationPerRange <= 0 && Math.Abs(sp.Duration - k.Dur) < 0.006) ?? found.FirstOrDefault(sp => sp.DurationPerRange > 0) ?? found.FirstOrDefault();
                    if (spec != null) via = "ability";
                }
            }
            string key = (spec != null ? spec.Source.Name : "?" + (wire(k.Ability) != null ? wire(k.Ability).Name : k.Ability.ToString(Inv))) + " -> " + k.Name;
            Dictionary<string, int> ps; if (!perSource.TryGetValue(key, out ps)) perSource[key] = ps = new Dictionary<string, int>();
            Inc(ps, "observed");
            var p0 = Pos(At(k.T, k.S));
            if (spec == null) { Inc(missing, key); continue; }
            predicted++; Inc(ps, "predicted");
            if (spec.Condition != null) Inc(ps, "variant:" + spec.Condition);
            if (spec.Type.Id == k.TypeId) { typeOk++; Inc(ps, "typeOk"); }
            bool durScored = false;
            if (!spec.Pull) { durScored = true; if (DurOk(spec.Duration, k.Dur)) { durOk++; Inc(ps, "durationOk"); } }
            if (!p0.HasValue) { Inc(ps, "noTargetPose"); continue; }
            var hit = new KnockbackHit { TargetPos = p0.Value, InputDirection = Vec(Held(k.T, k.S, "InputDirection")) ?? default(Vector2), MovementSpeed = (float)(Held(k.T, k.S, "MovementSpeed") is object ms && ms != null ? D(ms) : 0) };
            var op = Pos(At(k.O, k.S)) ?? Pos(At(k.O, k.S - 1)); hit.OwnerPos = op ?? p0.Value;
            hit.OwnerAim = Vec(Held(k.O, k.S - 1, "AimDirection")) ?? Vec(Held(k.O, k.S, "AimDirection")) ?? new Vector2(1, 0);
            if (src != null)
            {
                hit.SourceDirection = Vec(src.Latest("Direction", k.S));
                hit.SourceCenter = Vec(src.Latest("TargetPosition", k.S)) ?? Vec(src.Latest("Position", k.S));
            }
            Vector2 tp, dir; float dur;
            KnockbackRules.Plan(spec, hit, out tp, out dur, out dir);
            if (!durScored && DurOk(dur, k.Dur)) { durOk++; Inc(ps, "durationOk"); }
            double e = V2.Dist(tp, k.TP);
            var obsVec = new Vector2(k.TP.X - p0.Value.X, k.TP.Y - p0.Value.Y);
            double distErr = V2.Dist(tp, p0.Value) - V2.Len(obsVec);
            double angErr = V2.Len(obsVec) > 0.05 ? Ang(dir, obsVec) : double.NaN;
            bool inputHeld = V2.Len(hit.InputDirection) > 0.5f;
            KnockbackRules.UseInputInfluence = false; Vector2 tpNo, dNo; float durNo; KnockbackRules.Plan(spec, hit, out tpNo, out durNo, out dNo); KnockbackRules.UseInputInfluence = true;
            double eNo = V2.Dist(tpNo, k.TP);
            // before: the current host rule (own constants only, push away from owner (melee/dash) or the projectile position, distance KnockbackRange, no input)
            Vector2? tpBefore = BeforeRule(src, k, hit, p0.Value, Pos(At(k.T, k.S - 1)) ?? p0.Value);
            if (spec.Modeled)
            {
                modeled++;
                AddL(err, "after:tpError", e); AddL(err, "noInput:tpError", eNo);
                AddL(err, inputHeld ? "after:tpError(inputHeld)" : "after:tpError(noInput)", e);
                AddL(err, inputHeld ? "noInput:tpError(inputHeld)" : "noInput:tpError(noInput)", eNo);
                AddL(err, "after:distanceResidual(abs)", Math.Abs(distErr));
                if (!double.IsNaN(angErr) && !inputHeld) AddL(err, "after:angleResidual_deg(noInput)", angErr);
                if (e <= 0.10) { tpOk10++; Inc(ps, "tp<=0.10"); }
                if (e <= 0.05) { tpOk5++; Inc(ps, "tp<=0.05"); }
                if (tpBefore.HasValue) { beforePred++; double eb = V2.Dist(tpBefore.Value, k.TP); AddL(err, "before:tpError", eb); AddL(err, "after:tpError(sameSet)", e); if (eb <= 0.10) beforeTp10++; }
                AddL(err, "byFrom:" + spec.From + ":tpError", e);
            }
            else Inc(ps, "bespoke");
            if (rows.Count < 2000)
                rows.Add(new Dictionary<string, object> { { "rec", k.Rec }, { "tick", k.S }, { "type", k.Name }, { "source", spec.Source.Name }, { "via", via + (spec.Via != "self" ? " " + spec.Via : "") },
                    { "from", spec.From.ToString() }, { "durObs", k.Dur }, { "durPred", Math.Round(dur, 3) }, { "tpErr", Math.Round(e, 3) }, { "tpErrNoInput", Math.Round(eNo, 3) },
                    { "input", inputHeld }, { "modeled", spec.Modeled } });
        }

        // ---------------------------------------------------------------- precision over tracked enemy hits
        var kbIdx = kbs.GroupBy(k => k.Rec + "/" + k.Target).ToDictionary(g => g.Key, g => g.ToList());
        int explainedByVariant = 0, hitsN = 0, predHits = 0, predHitsKb = 0, kbNotPred = 0, beforePredHits = 0, beforePredHitsKb = 0;
        var fpBy = new Dictionary<string, int>(); var tpBy = new Dictionary<string, int>(); var fnBy = new Dictionary<string, int>(); var beforeFpBy = new Dictionary<string, int>();
        foreach (var s in srcs.Where(x => x.Kind != 'D' && x.Type != null))
        {
            foreach (var h in s.Hits())
            {
                int? team; if (!s.CharTeam.TryGetValue(h.Key, out team) || team == s.Team) continue;   // enemy characters only
                Dictionary<int, object[]> poses = s.Chars[h.Key];
                Func<int, bool> deadAt = t => { object[] pose; return poses.TryGetValue(t, out pose) && pose.Length > 4 && pose[4] is object[] && ((object[])pose[4]).Any(f => (string)f == "IsDead" || (string)f == "IsUnHitable"); };
                bool dead = deadAt(h.Value - 1) && deadAt(h.Value);   // dead bodies / unhittable on the hit tick and the tick before
                hitsN++;
                List<Kb> L; kbIdx.TryGetValue(s.Rec + "/" + h.Key, out L);
                bool obs = L != null && L.Any(k => k.Owner == s.Owner && k.S >= h.Value - 3 && k.S <= h.Value + 1);
                var spec = KnockbackRules.For(s.Type);
                bool pred = spec != null && !dead;
                bool before = s.Type.HasConst("KnockbackType") && (s.Type.Float("KnockbackDuration", 0) > 0);
                if (pred) { predHits++; if (obs) { predHitsKb++; Inc(tpBy, s.Name); } else Inc(fpBy, s.Name + (dead ? " (dead)" : "")); }
                else if (obs)
                {
                    kbNotPred++;
                    var ok = L.First(k => k.Owner == s.Owner && k.S >= h.Value - 3 && k.S <= h.Value + 1);
                    var v = KnockbackRules.Variants(s.Type).FirstOrDefault(x => x.Type.Id == ok.TypeId && DurFits(x, ok));
                    if (v != null) { explainedByVariant++; Inc(fnBy, s.Name + " (" + v.Condition + ")"); } else Inc(fnBy, s.Name);
                }
                if (before) { beforePredHits++; if (obs) beforePredHitsKb++; else Inc(beforeFpBy, s.Name); }
            }
        }

        var res = new Dictionary<string, object>();
        res["scope"] = "KnockbackRules.For(source) + Plan(): which hits knock back, which object type spawns, Duration, TargetPosition (push direction + input influence). " +
            "Every v410 Knockback-family spawn joined to its source (tracked object with the same owner/AbilityType alive on the spawn tick, else an object reachable from the ability whose rule spawns the observed type).";
        res["rule"] = new List<object> {
            "Carrier = the hitting object when it declares KnockbackType with KnockbackRange>0 & KnockbackDuration>0 (or KnockbackDurationPerRange/PerDistance), UseKnockback!=False and not IsGrip; else the buff it applies (DebuffType/BuffType/...) when that buff declares one.",
            "Spawned type = carrier.KnockbackType; Duration = KnockbackDuration (pulls: KnockbackBaseDuration + KnockbackDurationPerRange|PerDistance * distance).",
            "Direction: Projectile -> travel Direction; Melee/Dash/Channeling -> owner AimDirection; TravelBuff landing/PBAoE/aura buff -> owner->target; Throw/AreaObject -> centre->target; pull -> target->owner, stopping " + KnockbackRules.PullStopDistance + " m short.",
            "TargetPosition = P0 (target pose on the spawn tick) + dir*KnockbackRange + unit(InputDirection) * Influence*MovementSpeed*Duration*g, g = KnockbackCanCastAbilities ? 1-exp(-(Range/Duration)/" + KnockbackRules.InfluenceSpeed + ") : 1, Influence = KnockbackInfluence (default 1).",
            "Exceptions: MalevolentSpiritSecond never knocks back; ElectricShield, PolarBarrierProjectile(Alt), SpiritGuide distance, SeismicShockDebuff influence are bespoke (spawned, target approximate)." };
        res["recall"] = new Dictionary<string, object> {
            { "observedKnockbacks", kbs.Count }, { "predicted", predicted }, { "recallPct", Math.Round(100.0 * predicted / kbs.Count, 1) }, { "typeOk", typeOk }, { "durationOk(wire 0.01 truncation)", durOk },
            { "modeledTargets", modeled }, { "targetWithin0.10m", tpOk10 }, { "targetWithin0.05m", tpOk5 },
            { "notPredictedBySource", missing.OrderByDescending(x => x.Value).ToDictionary(x => x.Key, x => (object)x.Value) } };
        res["precision"] = new Dictionary<string, object> {
            { "enemyHits(tracked projectile/melee/throw/area)", hitsN }, { "predictedKnockback", predHits }, { "predictedAndObserved", predHitsKb },
            { "precisionPct", predHits > 0 ? Math.Round(100.0 * predHitsKb / predHits, 1) : double.NaN }, { "observedButNotPredicted", kbNotPred }, { "ofWhichConditionalVariant(owner/target buff state not in the tracks)", explainedByVariant },
            { "falsePositivesBySource", fpBy.OrderByDescending(x => x.Value).ToDictionary(x => x.Key, x => (object)x.Value) },
            { "missedBySource", fnBy.OrderByDescending(x => x.Value).ToDictionary(x => x.Key, x => (object)x.Value) },
            { "truePositivesBySource", tpBy.OrderByDescending(x => x.Value).ToDictionary(x => x.Key, x => (object)x.Value) } };
        res["before"] = new Dictionary<string, object> {
            { "rule", "host rule before this change (MatchSim.Knockback): own KnockbackType + KnockbackDuration>0, push away from the owner (melee/dash) or the projectile position, distance KnockbackRange, no input influence, no applied-buff carriers, no pulls by distance" },
            { "precision_predictedKnockback", beforePredHits }, { "precision_predictedAndObserved", beforePredHitsKb },
            { "precisionPct", beforePredHits > 0 ? Math.Round(100.0 * beforePredHitsKb / beforePredHits, 1) : double.NaN },
            { "falsePositivesBySource", beforeFpBy.OrderByDescending(x => x.Value).ToDictionary(x => x.Key, x => (object)x.Value) },
            { "recall_knockbacksWithOwnConstantSource", beforePred }, { "targetWithin0.10m", beforeTp10 } };
        res["residuals_m"] = err.OrderBy(x => x.Key).ToDictionary(x => x.Key, x => (object)Pct(x.Value));
        res["bySource"] = perSource.OrderByDescending(x => x.Value["observed"]).ToDictionary(x => x.Key, x => (object)x.Value.ToDictionary(y => y.Key, y => (object)y.Value));
        res["tunables"] = new Dictionary<string, object> { { "InfluenceSpeed", KnockbackRules.InfluenceSpeed }, { "PullStopDistance", KnockbackRules.PullStopDistance } };
        res["influenceFit"] = InfluenceFit(kbs, srcs, byKey, wire);
        res["rows"] = rows;
        return res;
    }

    /// <summary>Scan InfluenceSpeed: median target error over modeled, input-held knockbacks.</summary>
    static Dictionary<string, object> InfluenceFit(List<Kb> kbs, List<Src> srcs, Dictionary<string, List<Src>> byKey, Func<int, RetailType> wire)
    {
        var res = new Dictionary<string, object>(); float keep = KnockbackRules.InfluenceSpeed;
        foreach (var v in new[] { 3f, 4f, 5f, 6f, 7f, 8f, 1e9f })
        {
            KnockbackRules.InfluenceSpeed = v; var errs = new List<double>();
            foreach (var k in kbs)
            {
                List<Src> cands; if (!byKey.TryGetValue(k.Rec + "/" + k.Owner + "/" + k.Ability, out cands)) continue;
                var src = cands.FirstOrDefault(s => s.S <= k.S && (!s.E.HasValue || s.E.Value >= k.S - 1) && KnockbackRules.For(s.Type) != null && KnockbackRules.For(s.Type).Type.Id == k.TypeId);
                if (src == null) continue; var spec = KnockbackRules.For(src.Type); if (!spec.Modeled || spec.Pull) continue;
                var p0 = Pos(At(k.T, k.S)); if (!p0.HasValue) continue;
                var inp = Vec(Held(k.T, k.S, "InputDirection")) ?? default(Vector2); if (V2.Len(inp) < 0.5f) continue;
                var ms = Held(k.T, k.S, "MovementSpeed");
                var hit = new KnockbackHit { TargetPos = p0.Value, InputDirection = inp, MovementSpeed = ms == null ? 0 : (float)D(ms), OwnerPos = Pos(At(k.O, k.S)) ?? p0.Value,
                    OwnerAim = Vec(Held(k.O, k.S - 1, "AimDirection")) ?? new Vector2(1, 0), SourceDirection = Vec(src.Latest("Direction", k.S)), SourceCenter = Vec(src.Latest("TargetPosition", k.S)) ?? Vec(src.Latest("Position", k.S)) };
                Vector2 tp, dir; float dur; KnockbackRules.Plan(spec, hit, out tp, out dur, out dir);
                errs.Add(V2.Dist(tp, k.TP));
            }
            res[v > 1e8 ? "g=1(speed*duration)" : "InfluenceSpeed=" + v] = Pct(errs);
        }
        KnockbackRules.InfluenceSpeed = keep;
        return res;
    }

    static Vector2? BeforeRule(Src src, Kb k, KnockbackHit hit, Vector2 p0, Vector2 pPrev)
    {
        if (src == null || src.Type == null || !src.Type.HasConst("KnockbackType")) return null;
        float range = src.Type.Single("KnockbackRange", 0), dur = src.Type.Single("KnockbackDuration", 0);
        if (dur <= 0) return null;
        bool pull = src.Type.Bool("IsGrip") || src.Type.Bool("Pull");
        Vector2 from = hit.OwnerPos;
        if (src.Kind == 'P')
        {   // projectile position at the hit tick (straight flight)
            var st = Vec(src.Latest("StartPosition", k.S)); var d = Vec(src.Latest("Direction", k.S));
            if (st.HasValue && d.HasValue)
            {
                float age = Math.Max(0, (float)(MsAt(k) - src.SpawnMs) / 1000f), sp = src.Type.Single("Speed", 0), rg = (float)(PNum(src.Spawn, "Range") ?? src.Type.Float("Range", 0));
                var n = V2.Norm(d.Value); float tr = Math.Min(sp * age, rg); from = new Vector2(st.Value.X + n.X * tr, st.Value.Y + n.Y * tr);
            }
        }
        else if (src.Kind == 'M') from = hit.SourceCenter ?? hit.OwnerPos;
        var dir = Displacement.PushDirection(from, pPrev, pull);
        if (V2.Len(dir) < 1e-4f) dir = V2.Norm(hit.OwnerAim);
        return new Vector2(p0.X + dir.X * range, p0.Y + dir.Y * range);
    }
    /// <summary>Wire Duration has 0.01 precision and is truncated (EvilClutch 0.08*4.809 = 0.3847 is sent as 0.38).</summary>
    static bool DurOk(double pred, double obs) { return pred - obs >= -0.006 && pred - obs < 0.0105; }
    static bool DurFits(KnockbackSpec s, Kb k) { return s.Pull || DurOk(s.Duration, k.Dur); }
    static int MsAt(Kb k) { var p = At(k.T, k.S); object o; return p != null && p.TryGetValue("ms", out o) ? Convert.ToInt32(o) : 0; }

    static IEnumerable<RetailType> Reach(RetailType ability, int depth)
    {
        var seen = new HashSet<int> { ability.Id }; var frontier = new List<RetailType> { ability };
        for (int d = 0; d < depth; d++)
        {
            var next = new List<RetailType>();
            foreach (var t in frontier)
                foreach (var c in t.Consts.Values)
                {
                    if (c.ValueType != "GameObjectTypeId" || c.Name.StartsWith("Upgrade", StringComparison.Ordinal) || c.Name.StartsWith("Parent", StringComparison.Ordinal) || c.Name == "AbilityType") continue;
                    var r = t.TypeRef(c.Name); if (r == null || !seen.Add(r.Id)) continue;
                    next.Add(r); yield return r;
                }
            frontier = next;
        }
    }

    static Src MakeSrc(char kind, Dictionary<string, object> r, RetailCatalog cat)
    {
        var s = new Src { Kind = kind, Rec = (string)r["recording"], Name = (string)r["objectName"], TypeId = Convert.ToInt32(r["objectTypeId"]), S = Convert.ToInt32(r["spawnTick"]),
                          E = r["removalTick"] == null ? (int?)null : Convert.ToInt32(r["removalTick"]), Spawn = r["spawnState"] as Dictionary<string, object>, Removal = r["removal"] as Dictionary<string, object> };
        object o; s.Owner = r.TryGetValue("owner", out o) ? Ent(o) : null;
        s.SpawnMs = r.TryGetValue("spawnMillis", out o) && o != null ? Convert.ToInt32(o) : 0;
        s.Ability = s.Spawn != null && s.Spawn.TryGetValue("AbilityType", out o) && o != null ? Convert.ToInt32(o) : 0;
        s.Team = s.Spawn != null && s.Spawn.TryGetValue("Team", out o) && o != null ? (int?)Convert.ToInt32(o) : null;
        RetailType t; if (cat.TryGet(s.TypeId, out t)) s.Type = t;
        if (kind == 'D' && s.Spawn != null && !s.Spawn.ContainsKey("Direction") && r.TryGetValue("ownerTrack", out o))
        {   // dash heading (server-only Direction) = TargetPosition - owner pose on the dash spawn tick
            var p = At(Track(o), s.S); var tp = PVec(s.Spawn, "TargetPosition"); var op = Pos(p);
            if (tp.HasValue && op.HasValue && V2.Dist(tp.Value, op.Value) > 0.1f) s.Spawn["Direction"] = new object[] { (double)(tp.Value.X - op.Value.X), (double)(tp.Value.Y - op.Value.Y) };
        }
        if (r.TryGetValue("updates", out o) && o is object[])
            foreach (Dictionary<string, object> u in (object[])o) s.Updates.Add(new KeyValuePair<int, Dictionary<string, object>>(Convert.ToInt32(u["tick"]), (Dictionary<string, object>)u["fields"]));
        if (r.TryGetValue("characterTrack", out o) && o is object[])
            foreach (Dictionary<string, object> c in (object[])o)
            {
                int e = Ent(c["entity"]).Value; object tm; s.CharTeam[e] = c.TryGetValue("Team", out tm) && tm != null ? (int?)Convert.ToInt32(tm) : null;
                var poses = new Dictionary<int, object[]>(); foreach (object[] p in (object[])c["poses"]) poses[Convert.ToInt32(p[0])] = p; s.Chars[e] = poses;
            }
        return s;
    }

    static double Ang(Vector2 a, Vector2 b)
    {
        double la = V2.Len(a), lb = V2.Len(b); if (la < 1e-6 || lb < 1e-6) return double.NaN;
        return Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(a, b) / (la * lb)))) * 180 / Math.PI;
    }
    static void Inc(Dictionary<string, int> d, string k) { int v; d.TryGetValue(k, out v); d[k] = v + 1; }
    static void AddL(Dictionary<string, List<double>> d, string k, double v) { List<double> l; if (!d.TryGetValue(k, out l)) d[k] = l = new List<double>(); l.Add(v); }
    static Dictionary<string, object> Pct(IEnumerable<double> values)
    {
        var s = values.Where(x => !double.IsNaN(x)).OrderBy(x => x).ToList();
        if (s.Count == 0) return new Dictionary<string, object> { { "n", 0 } };
        Func<double, double> q = p => Math.Round(s[Math.Min(s.Count - 1, Math.Max(0, (int)Math.Ceiling(p * s.Count) - 1))], 4);
        return new Dictionary<string, object> { { "n", s.Count }, { "p50", q(.5) }, { "p75", q(.75) }, { "p90", q(.9) }, { "p99", q(.99) }, { "max", q(1) } };
    }
}
