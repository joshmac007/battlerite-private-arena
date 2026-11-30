// ZanderGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...]
// Replay-seeded gate for the Zander kit scripts (Kits/Zander/ZanderKit.cs) on every v410 recording with a MirrorMage (Zander; retail folder
// Characters\MirrorMage, champion id 1496688063). Only 261124-053721 has one (four champion entities over the rounds).
// Same host model as LucieGate/FreyaGate: the gate mirrors the recorded world tick by tick, creates a KitObject for every Zander-owned object a
// script drives (Owner / OriginalOwner chain; state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved
// like MatchSim would, and compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : predicted Damage by Zander vs his Damage stat rise
//   energy   : predicted EnergyGain vs his Energy rise (ally-hit energy scaled by the effective heal; ticks where Energy fell are skipped)
//   heal     : predicted effective heals (min(amount, MaxRecoveryHealth - Health)) vs his Support stat rise
//   shield   : predicted Shield (Showdown) vs the recipient's Shield rise
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, knockback TargetPosition) vs recorded Zander-owned buff spawns
//   spawns   : predicted Spawn (volley cards, clone spawners, clones, text buffs, portal areas, Prestige duplicates) vs recorded owned spawns of
//              that type on the tick (StartPosition/Position within 0.25 m, Direction within 3 deg, clone Health/Duration)
//   consume  : predicted RemoveBuff (StackedDeckBuff) vs recorded removal; recorded early removals recalled
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded (cards, Grand Conjuration)
// Host events the gate supplies: projectile hits = recorded removal Target; Grand Conjuration pierce hits = growth of the synced Targets list
// (+ removal LastTargetHit); the never-sent TrickShotSpawn is synthesised on the tick Zander's TrickShotLeft spawns (Position = his pre-move pose,
// Direction = the card's, AimPoint = pose + synced AimDirection x AimLength of the previous tick).
// Report: outputs/Data host - Zander kit gate.json
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Components;
using DataHost.Kits;
using DataHost.Kits.Zander;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class ZanderGate
{
    static TextWriter Out;
    static readonly string[] V410 = { "261124-053721", "261124-055058", "261124-060238", "261126-032744", "260623-093850" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;   // Damage / Support stats are synced at 0.1 precision
    const int ReplacedPayload = 236468642, TargetGonePayload = 1194798476, WallPayload = -6723727, RangePayload = -1913042087;
    const string Champion = "MirrorMage";

    static int Main(string[] args)
    {
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        System.Threading.Thread.CurrentThread.CurrentCulture = Inv;
        string root = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        RetailPaths.GameRoot = root; RetailBoot.Install(); RetailRuntime.Install(root);
        return Run(args, root);
    }

    // ------------------------------------------------------------ replay field helpers
    static EntityId? ParseId(string s) { var m = IdRx.Match(s); if (!m.Success || m.Groups[1].Value == "0") return null; return new EntityId(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)); }
    static EntityId? Ref(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; return ParseId(v.ToString()); }
    static EntityId? RefField(RemovalField f) { return ParseId(f.Value.ToString()); }
    static double F(EntityState e, string f, double def = double.NaN)
    {
        GameValue v; if (!e.TryGet(f, out v)) return def;
        try { switch (v.Type) { case GameValueType.Float: { float x = v; return x; } case GameValueType.Int: { int x = v; return x; } case GameValueType.Bool: { bool x = v; return x ? 1 : 0; } } } catch { }
        return def;
    }
    static Vector2? Vec(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; var m = VecRx.Match(v.ToString()); if (!m.Success) return null; return new Vector2(float.Parse(m.Groups[1].Value, Inv), float.Parse(m.Groups[2].Value, Inv)); }
    static int TypeRef(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return 0; var m = NumRx.Match(v.ToString()); return m.Success ? int.Parse(m.Value) : 0; }
    static EntityId Id(EntityState e) { return new EntityId(e.Index, e.Generation); }
    static List<EntityId> Items(EntityState e, string f) { var it = e.GetItems(f); var l = new List<EntityId>(); if (it == null) return l; foreach (var x in it) { if (x == null) continue; var id = ParseId(x.ToString()); if (id.HasValue) l.Add(id.Value); } return l; }

    // ------------------------------------------------------------ tallies
    sealed class Tally
    {
        public readonly SortedDictionary<string, int[]> C = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        public void Add(string k, bool pass) { int[] c; if (!C.TryGetValue(k, out c)) C[k] = c = new int[2]; c[0]++; if (pass) c[1]++; }
        public object Json() { return C.ToDictionary(kv => kv.Key, kv => (object)new Dictionary<string, object> { { "n", kv.Value[0] }, { "pass", kv.Value[1] }, { "rate", Rate(kv.Value[1], kv.Value[0]) } }); }
    }
    static object Rate(int p, int n) { return n == 0 ? (object)null : Math.Round(100.0 * p / n, 2); }
    static readonly Tally T = new Tally();
    static string Rec = "";
    static readonly Dictionary<string, List<string>> Fails = new Dictionary<string, List<string>>();
    static void Check(string obj, string check, bool pass, string detail = null)
    {
        T.Add(obj + "|" + check, pass);
        if (!pass && detail != null) { detail = Rec + " " + detail; List<string> l; if (!Fails.TryGetValue(obj + "|" + check, out l)) Fails[obj + "|" + check] = l = new List<string>(); if (l.Count < 12) l.Add(detail); }
    }
    static readonly SortedDictionary<string, List<double>> Dist = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
    static void Measure(string k, double v) { List<double> l; if (!Dist.TryGetValue(k, out l)) Dist[k] = l = new List<double>(); l.Add(v); }

    // ------------------------------------------------------------ mirrors
    sealed class Char
    {
        public EntityState E; public EntityId Id; public int Team; public float Radius = 0.5f;
        public Vector2 Pos; public bool HasPos; public Vector2? Aim; public float AimLen;
        public double Health, MaxRecovery, Shield, Energy, Damage, Support; public bool HaveStats;
        public bool Dead, UnHitable, HaveVitals;
        public List<KeyValuePair<string, KitEffect>> Pending = new List<KeyValuePair<string, KitEffect>>();
        public bool Visible { get { var m = E.Movement; return m == null || (m.LastSnapshotHadPosition && m.IsInLineOfSight); } }
    }
    sealed class Ctx : IKitContext
    {
        public int Now, Frame; public List<CharacterView> Views = new List<CharacterView>(); public RetailCatalog Cat; public MapGeometry Map;
        public Dictionary<EntityId, Char> Chars; public Dictionary<EntityId, HashSet<int>> Rites; public Dictionary<EntityId, List<KitBuffView>> Buffs;
        public Dictionary<EntityId, Vector2> Aim = new Dictionary<EntityId, Vector2>();
        public bool PostMove; public readonly List<KitEffect> Effects = new List<KitEffect>();
        public int NowMillis { get { return Now; } }
        public int FrameMillis { get { return Frame; } }
        public IReadOnlyList<CharacterView> Characters { get { return Views; } }
        public bool SweepMap(Vector2 a, Vector2 b, float r, int flags, out MapHit hit) { if (Map == null) { hit = default(MapHit); return false; } return Map.Sweep(a, b, r, flags, out hit); }
        public RetailCatalog Catalog { get { return Cat; } }
        public bool HasRite(EntityId c, int rite) { HashSet<int> s; return Rites.TryGetValue(c, out s) && s.Contains(rite); }
        public IEnumerable<KitBuffView> BuffsOn(EntityId t) { List<KitBuffView> l; return Buffs.TryGetValue(t, out l) ? l : Enumerable.Empty<KitBuffView>(); }
        public bool TryPosition(EntityId id, out Vector2 p) { Char c; p = default(Vector2); if (!Chars.TryGetValue(id, out c)) return false; if (PostMove) { p = CurrentPos(c); return true; } if (c.HasPos) { p = c.Pos; return true; } return false; }
        public Vector2? AimOf(EntityId c) { Vector2 v; return Aim.TryGetValue(c, out v) ? v : (Vector2?)null; }
        public void Emit(KitEffect e) { Effects.Add(e); }
    }
    sealed class Live
    {
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Projectile P; public EntityId Owner;
        public HashSet<EntityId> TargetsSeen;
    }

    static int Run(string[] args, string root)
    {
        var replays = V410;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Zander kit gate.json");

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        ZanderKit.Install(cat);
        var D = ZanderKit.Data;
        var champType = cat.Find(Champion);
        Out.WriteLine("champion type " + champType.Name + " " + champType.Id + " path " + champType.Path);
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(ZanderData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var replayInfo = new List<object>();

        foreach (var rn in replays)
        {
            var file = Directory.GetFiles(RetailPaths.Replays, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn));
            if (file == null) { Out.WriteLine("missing " + rn); continue; }
            var hdr = ReplayReader.ReadHeader(file); Rec = rn;
            var map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12");
            map.SetCollision(MapGeometry.SpawnBlock, false);
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, NetworkSchema.Default).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, NetworkSchema.Default);
            var chars = new Dictionary<EntityId, Char>(); var zander = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            HashSet<int> lastRites = null; var assumedRites = new HashSet<EntityId>();
            int ticks = 0, objects = 0; var spawnCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in w.Ticks())
            {
                ticks++;
                ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                foreach (var e in t.Spawned)
                    if (e.Has("Health") && e.Has("MaxHealth"))
                    {
                        RetailState rs; var ct = cat.Get(e.TypeId);
                        var c = new Char { E = e, Id = Id(e), Radius = ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                        if (e.TypeName == Champion) zander.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    // ArenaDummy has no synced position: kept far away so recorded (seeded) hits on it still reach the scripts
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (zander.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !zander.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) { rites[o.Value] = s; lastRites = s; assumedRites.Remove(o.Value); }
                    }
                // rite fallback: later rounds re-create the champion without a BattleriteStateSystem on the wire; the loadout is per player and
                // fixed for the match, so the last seen set is carried over (reported as assumed)
                foreach (var z in zander) if (!rites.ContainsKey(z) && lastRites != null) { rites[z] = lastRites; assumedRites.Add(z); }
                foreach (var z in zander) { Char zc; if (chars.TryGetValue(z, out zc) && zc.Aim.HasValue) ctx.Aim[z] = zc.Aim.Value; }

                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    if (o == null) continue;
                    EntityId champ;
                    if (zander.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    int cnt; spawnCounts.TryGetValue(e.TypeName, out cnt); spawnCounts[e.TypeName] = cnt + 1;
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                foreach (var e in t.Updated) { Live lu; if (live.TryGetValue(e, out lu) && lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e); }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // 1. OnTick for objects live before this tick
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                // 2a. synthesised TrickShotSpawn (never on the wire): one per Zander TrickShotLeft spawn
                foreach (var e in spawnedOwned.Where(x => x.TypeId == D.TrickShotSpawn.TypeId("ProjectileLeft")))
                {
                    var champ = owned[Id(e)]; Char zc; if (!chars.TryGetValue(champ, out zc)) continue;
                    var ko = new KitObject { Type = D.TrickShotSpawn, Id = new EntityId(-1, t.Number), Owner = champ, Team = zc.Team, SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(D.TrickShotSpawn) };
                    ko.State["Position"] = zc.Pos; ko.State["Direction"] = Vec(e, "Direction") ?? new Vector2(1, 0);
                    if (zc.Aim.HasValue) ko.State["AimPoint"] = zc.Pos + zc.Aim.Value * zc.AimLen;
                    var st = Vec(e, "StartPosition"); if (st.HasValue) Measure("TrickShotSpawn: |card StartPosition - (pre-move pose + 0.8 dir)| (m)", V2.Dist(st.Value, zc.Pos + V2.Norm(Vec(e, "Direction") ?? new Vector2(1, 0)) * 0.8f));
                    if (st.HasValue) Measure("TrickShotSpawn: |card StartPosition - (post-move pose + 0.8 dir)| (m)", V2.Dist(st.Value, CurrentPos(zc) + V2.Norm(Vec(e, "Direction") ?? new Vector2(1, 0)) * 0.8f));
                    ctx.Effects.Add(new KitEffect { Kind = (KitEffectKind)(-1), Cause = ko.Id, Note = "TrickShotSpawn" });
                    KitRegistry.Get(D.TrickShotSpawn.Id).OnSpawn(ctx, ko); objects++;
                    // research: what the clone copies aim at
                    foreach (var ce in spawnedOwned)
                    {
                        var cty = cat.Get(ce.TypeId); if (!(cty.Bool("IsDuplicate") || cty.HasConst("ParentSpell")) || cty.Name == "StackedDeckProjectile") continue;
                        var em = Emitter(ce, champ, D, chars); CloneInfo ci; if (!D.Clones.TryGetValue(em, out ci)) continue;
                        var cd = Vec(ce, "Direction"); var cs = Vec(ce, "StartPosition"); if (!cd.HasValue || !cs.HasValue) continue;
                        Char cc; var cp = chars.TryGetValue(em, out cc) && cc.HasPos ? cc.Pos : ci.SpawnPosition;
                        var ownerDir = V2.Norm(Vec(e, "Direction") ?? new Vector2(1, 0));
                        Func<Vector2, double> ang = pt => { var v = pt - cp; return V2.Len(v) < 1e-3f ? 180 : RetailGeometry.AngleDeg(cd.Value, v); };
                        string k = "clone aim (" + ci.Kind + ") vs ";
                        Measure(k + "prev-tick cursor point (deg)", ang(zc.Pos + (zc.Aim ?? ownerDir) * zc.AimLen));
                        var curAim = Vec(zc.E, "AimDirection"); double curLen = F(zc.E, "AimLength", zc.AimLen);
                        Measure(k + "current-tick cursor point (deg)", ang(CurrentPos(zc) + (curAim.HasValue ? V2.Norm(curAim.Value) : ownerDir) * (float)curLen));
                        Measure(k + "owner card dir x AimLength from card start (deg)", ang(Vec(e, "StartPosition").Value - ownerDir * 0.8f + ownerDir * zc.AimLen));
                        Measure(k + "owner pos + card dir x 6.5 (deg)", ang(zc.Pos + ownerDir * 6.5f));
                        Measure(k + "owner pos + card dir x 3.6 PerfectHitDistance (deg)", ang(zc.Pos + ownerDir * 3.6f));
                        Measure(k + "owner card dir copied (deg)", RetailGeometry.AngleDeg(cd.Value, ownerDir));
                        var cad = cc != null ? Vec(cc.E, "AimDirection") : null; if (cad.HasValue) Measure(k + "clone synced AimDirection this tick (deg)", RetailGeometry.AngleDeg(cd.Value, cad.Value));
                        Measure(k + "|StartPosition - clone pose| - 0.8 (m)", V2.Dist(cs.Value, cp) - 0.8);
                        // implied cursor distance: owner origin O + ownerDir * L meets the clone ray cp + cd * s
                        var O = Vec(e, "StartPosition").Value - ownerDir * 0.8f; var ed = V2.Norm(cd.Value);
                        double den = ownerDir.X * ed.Y - ownerDir.Y * ed.X;
                        if (Math.Abs(den) > 0.05)
                        {
                            var w0 = cp - O; double L = (w0.X * ed.Y - w0.Y * ed.X) / den;
                            Measure(k + "implied cursor distance - prev AimLength (m)", L - zc.AimLen);
                            Measure(k + "implied cursor distance - current AimLength (m)", L - F(zc.E, "AimLength", zc.AimLen));
                            Measure(k + "implied cursor distance (m)", L);
                            Measure(k + "prev AimLength (m)", zc.AimLen);
                            Measure(k + "implied - min(AimLength, 7.3) (m)", L - Math.Min(zc.AimLen, 7.3));
                            Measure(k + "implied - min(AimLength, 6.5) (m)", L - Math.Min(zc.AimLen, 6.5));
                            Measure(k + "implied - min(AimLength, 6.0) (m)", L - Math.Min(zc.AimLen, 6.0));
                        }
                    }
                }
                // 2b. new objects: OnSpawn + OnTick
                foreach (var e in spawnedOwned)
                {
                    var type = cat.Get(e.TypeId); var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (ProjectileDef.IsProjectileFamily(type) && kitTypes.Contains(e.TypeId)) StartFlight(e, type, Emitter(e, champ, D, chars), champ, t.Ms, live);
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    { Char zc; if (chars.TryGetValue(champ, out zc) && zc.Aim.HasValue && zc.HasPos) ko.State["AimPoint"] = zc.Pos + zc.Aim.Value * zc.AimLen; }
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts: projectile flights (component), Grand Conjuration pierce list, recorded projectile hits
                foreach (var l in live.Values.ToList()) if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                foreach (var l in live.Values.ToList())
                {
                    if (l.O == null || !(l.S is GrandConjurationScript) || !(t.Spawned.Contains(l.E) || t.Updated.Contains(l.E))) continue;
                    if (l.TargetsSeen == null) l.TargetsSeen = new HashSet<EntityId>();
                    foreach (var tid in Items(l.E, "Targets")) PierceHit(ctx, l, tid);
                }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    if (l.P != null) ScoreFlight(l, rem, t, chars);
                    if (l.O == null) continue;
                    if (l.S is GrandConjurationScript)
                    {
                        if (l.TargetsSeen == null) l.TargetsSeen = new HashSet<EntityId>();
                        var lt = rem.Fields.FirstOrDefault(f => f.Name == "LastTargetHit"); var lid = lt != null ? RefField(lt) : null;
                        if (lid.HasValue) PierceHit(ctx, l, lid.Value);
                        continue;
                    }
                    var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target");
                    if (tf != null && l.P != null)
                    {
                        var tid = RefField(tf); var view = ctx.Views.FirstOrDefault(v => tid.HasValue && v.Id == tid.Value);
                        if (tid.HasValue && view.Id == tid.Value) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                        else if (tid.HasValue) T.Add("(hit target not mirrored)|" + l.Type, true);
                    }
                }
                // 4. post-move: OnMoved, then removals
                ctx.PostMove = true;
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, Why(kv.Value.Record)); }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, zander, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
                // 6. mirrors (buffs: every spawn with a Target whose type is a Buff)
                foreach (var r in t.Removed)
                {
                    if (r.Final == null) continue; KitBuffView bv;
                    if (buffEnt.TryGetValue(r.Final, out bv)) { buffEnt.Remove(r.Final); List<KitBuffView> lst; if (buffs.TryGetValue(bv.Target, out lst)) lst.RemoveAll(x => x.Id == bv.Id); }
                }
                foreach (var e in t.Spawned)
                {
                    var tg = Ref(e, "Target"); if (tg == null) continue;
                    var ty = cat.Get(e.TypeId); if (ty == null || !ty.Is("Buff")) continue;
                    var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0) };
                    buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                }
                Advance(chars, t);
            }
            Out.WriteLine(rn + ": MirrorMage " + string.Join(",", zander) + " ticks " + ticks + " scripted objects " + objects);
            if (zander.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "mirrorMage", zander.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "ownedSpawnsByType", spawnCounts.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
                    { "ritesAssumedFromEarlierRound", assumedRites.Select(x => x.ToString()).ToList() },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
            D.Clones.Clear();
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    static void PierceHit(Ctx ctx, Live l, EntityId tid)
    {
        if (!l.TargetsSeen.Add(tid)) return;
        var view = ctx.Views.FirstOrDefault(v => v.Id == tid);
        if (view.Id != tid) { T.Add("(hit target not mirrored)|" + l.Type, true); return; }
        ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
    }

    static string Why(RemovalRecord rem)
    {
        if (rem.Fields.Any(f => f.Name == "Interrupted")) return "Interrupted";
        if (rem.Fields.Any(f => f.Hash == ReplacedPayload)) return "Replaced";
        if (rem.Fields.Any(f => f.Hash == TargetGonePayload)) return "TargetGone";
        if (rem.Fields.Any(f => f.Name == "LastTick")) return "LastTick";
        if (rem.Fields.Any(f => f.Name == "Duration")) return "Expired";
        if (rem.Fields.Any(f => f.Hash == WallPayload)) return "Wall";
        if (rem.Fields.Count == 0) return "Broken";
        return "Other";
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        if (p[0] == "UseSupportCredits") { UseSupportCredits = p.Length < 2 || p[1] == "1"; return; }
        if (p[0] == "UseCatalystCredit") { UseCatalystCredit = p.Length < 2 || p[1] == "1"; return; }
        var f = typeof(ZanderKit.Measured).GetField(p[0]); if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    static KitEffect Marker(Live l) { return new KitEffect { Kind = (KitEffectKind)(-1), Cause = l.O != null ? l.O.Id : Id(l.E), Note = l.Type }; }
    static Vector2 CurrentPos(Char c) { var m = c.E.Movement; if (m != null && m.HasPosition) return m.Position; var fp = Vec(c.E, "Position"); return fp ?? c.Pos; }

    static void Seed(StateBag s, string name, EntityState e)
    {
        GameValue v; if (!e.TryGet(name, out v)) return;
        switch (v.Type)
        {
            case GameValueType.Float: { float x = v; s[name] = x; break; }
            case GameValueType.Int: { int x = v; s[name] = x; break; }
            case GameValueType.Bool: { bool x = v; s[name] = x; break; }
            case GameValueType.Vector2: { var p = Vec(e, name); if (p.HasValue) s[name] = p.Value; break; }
            default: { var r = Ref(e, name); if (r.HasValue) s[name] = r.Value; break; }
        }
    }

    static void Advance(Dictionary<EntityId, Char> chars, ReplayTick t)
    {
        foreach (var c in chars.Values)
        {
            var e = c.E;
            var m = e.Movement; if (m != null && m.HasPosition) { c.Pos = m.Position; c.HasPos = true; }
            else { var fp = Vec(e, "Position"); if (fp.HasValue) { c.Pos = fp.Value; c.HasPos = true; } }
            var ad = Vec(e, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) c.Aim = V2.Norm(ad.Value);
            c.AimLen = (float)F(e, "AimLength", c.AimLen);
            c.Health = F(e, "Health", c.Health); c.MaxRecovery = F(e, "MaxRecoveryHealth", F(e, "MaxHealth", c.MaxRecovery)); c.Shield = F(e, "Shield", 0); c.HaveVitals = !double.IsNaN(c.Health);
            c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.Dead = F(e, "IsDead", 0) != 0 || F(e, "Health", 1) <= 0; c.UnHitable = F(e, "IsUnHitable", 0) != 0;
        }
    }

    /// <summary>The object a card is fired from (its server Owner; OriginalOwner stays Zander): clone copies (IsDuplicate / ParentSpell types) start
    /// at a live clone of the champion, the nearest one to StartPosition. The Projectile component never hits its owner, so a clone's card skips the
    /// clone and may hit Zander (OwnerCollisionFilter).</summary>
    static EntityId Emitter(EntityState e, EntityId champ, ZanderData D, Dictionary<EntityId, Char> chars)
    {
        var t = D.Cat.Get(e.TypeId);
        bool copy = t.Bool("IsDuplicate") || t.HasConst("ParentSpell");
        if (!copy || t.Name == "StackedDeckProjectile") return champ;
        if (t.Name == "StackedDeckProjectile") return champ;
        var st = Vec(e, "StartPosition"); if (!st.HasValue) return champ;
        EntityId best = champ; double bd = 2.0;
        foreach (var c in D.Clones.Values)
        {
            if (c.Owner != champ) continue;
            Char cc; var p = chars.TryGetValue(c.Id, out cc) && cc.HasPos ? cc.Pos : c.SpawnPosition;
            double dist = V2.Dist(p, st.Value); if (dist < bd) { bd = dist; best = c.Id; }
        }
        return best;
    }

    // ------------------------------------------------------------ flights (Projectile component, replay seed)
    static void StartFlight(EntityState e, RetailType type, EntityId emitter, EntityId champ, int ms, Dictionary<EntityState, Live> live)
    {
        var st = Vec(e, "StartPosition"); var dir = Vec(e, "Direction"); double range = F(e, "Range", double.NaN);
        if (!st.HasValue || !dir.HasValue || double.IsNaN(range)) return;
        // Owner on the wire is Zander (champ); clone-fired copies (IsDuplicate + OwnerCollisionFilter) skip their emitting clone via FiredFrom
        // and can hit Zander at OwnerCollisionRadius.
        var p = Projectile.FromSynced(ProjectileDef.For(type), Id(e), champ, (int)F(e, "Team", 0), st.Value, dir.Value, (float)range, ms);
        if (emitter != champ) p.State["FiredFrom"] = emitter;
        live[e] = new Live { E = e, Type = type.Name, P = p, Owner = champ };
    }
    static void ScoreFlight(Live l, RemovalRecord rem, ReplayTick t, Dictionary<EntityId, Char> chars)
    {
        var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target"); var tid = tf != null ? RefField(tf) : null;
        bool isChar = tid.HasValue && chars.ContainsKey(tid.Value);
        bool range = rem.Fields.Any(f => f.Hash == RangePayload);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : "other";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr + " payload " + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString()))); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : pr.Kind == RemovalKind.RangeEnd);
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // ------------------------------------------------------------ comparison
    static bool UseSupportCredits = true, UseCatalystCredit = true;
    static readonly HashSet<string> NotPredicted = new HashSet<string>(StringComparer.Ordinal) { "MirrorImageMoveBuff", "RabbitFormBuff", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "EffectEventSpell", "LinkEffectEventSpell", "MindgameMoveBuff", "MindgameMoveBuffSelf", "RabbitKick", "PortalBuffExtended" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> zander, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, ZanderData D, Dictionary<EntityState, Live> live)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }

        // effective heal per recipient this tick: min(sum, MaxRecoveryHealth - Health) on the previous tick's values
        var healEff = new Dictionary<int, double>();
        foreach (var g in effects.Select((kv, i) => new { kv, i }).Where(x => x.kv.Value.Kind == KitEffectKind.Heal).GroupBy(x => x.kv.Value.Target))
        {
            Char tc; double room = chars.TryGetValue(g.Key, out tc) ? Math.Max(0, tc.MaxRecovery - tc.Health) : 1e9;
            foreach (var x in g) { double eff = Math.Min(room, x.kv.Value.Amount); room -= eff; healEff[x.i] = eff; }
        }
        var effList = effects.Select((kv, i) => new { kv, i }).ToList();
        Func<EntityId, bool> isClone = id => { Char x; return chars.TryGetValue(id, out x) && D.IsClone(x.E.TypeId); };

        foreach (var a in zander)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sup = F(c.E, "Support", 0);
            var mineNow = effList.Where(x => x.kv.Value.Source == a).Select(x =>
            {
                var ef = x.kv.Value;
                if (ef.Kind == KitEffectKind.Heal) { ef.Amount = (float)healEff[x.i]; }
                if (ef.Kind == KitEffectKind.Energy && ef.Note == "ScaleByHealed" && ef.Duration > 0)
                {
                    var heal = effList.FirstOrDefault(h => h.kv.Value.Kind == KitEffectKind.Heal && h.kv.Value.Cause == ef.Cause && h.kv.Value.Note == "card");
                    double healed = heal != null ? healEff[heal.i] : 0;
                    ef.Amount = (float)Math.Floor(ef.Amount * healed / ef.Duration + 1e-6);
                }
                return new KeyValuePair<string, KitEffect>(x.kv.Key, ef);
            }).ToList();
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Support = sup; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, dsu = sup - c.Support;
            var mine = c.Pending.Concat(mineNow).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            // Damage-stat credit (host rule, Effects fold): other attackers' damage on a carrier of Zander's ArcaneCatalyst is amplified by
            // AmplifyFactor and the extra part is credited to Zander (taken * f / (1 + f)).
            if (UseCatalystCredit)
                foreach (var x in chars.Values)
                {
                    if (x.Team == c.Team || !x.HaveVitals || !ctx.BuffsOn(x.Id).Any(b => b.TypeId == D.ArcaneCatalyst.Id && b.Owner == a)) continue;
                    double taken = Math.Max(0, x.Health - F(x.E, "Health", x.Health)) + Math.Max(0, x.Shield - F(x.E, "Shield", 0));
                    double own = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && kv.Value.Target == x.Id).Sum(kv => kv.Value.Amount);
                    double other = taken - own; if (other < 0.05) continue;
                    double f = D.ArcaneCatalyst.Single("AmplifyFactor");
                    mine.Add(new KeyValuePair<string, KitEffect>("ArcaneCatalyst", new KitEffect { Kind = KitEffectKind.Damage, Source = a, Target = x.Id, Amount = (float)(other * f / (1 + f)), Note = "amplify credit" }));
                }
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Sum(kv => kv.Value.Amount);
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            bool cloneDmg = mine.Any(kv => kv.Value.Kind == KitEffectKind.Damage && isClone(kv.Value.Target));
            if (pd > 0 || dd > 0.001)
            {
                bool credit = mine.Any(kv => kv.Value.Kind == KitEffectKind.Damage && kv.Value.Note == "amplify credit");
                Check(dk, cloneDmg ? "damage(incl. clone target)" : credit && dk != "ArcaneCatalyst" ? "damage(with amplify credit)" : dk == "ArcaneCatalyst" ? "damage(amplify credit)" : "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + "->" + kv.Value.Target + ":" + kv.Value.Amount.ToString("0.###") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
                if (pd > 0 && dd > 0.001) Measure("damage ratio recorded/predicted (" + dk + ")", dd / pd);
            }
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Amount > 0).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key + ":" + kv.Value.Amount + "(" + kv.Value.Note + ")")) + "]");
            }
            var heals = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).ToList();
            // Support credits that are Effects folds, not script heals (host rule, like Lucie's Weakening credit): damage prevented by Zander's
            // HeartsBuff (FortifyFactor f: prevented = taken * f / (1 - f)) and damage absorbed by his CardShieldBuff (Showdown) shields.
            var credits = new List<KeyValuePair<string, KitEffect>>();
            if (UseSupportCredits)
                foreach (var x in chars.Values)
                {
                    if (x.Team != c.Team || !x.HaveVitals) continue;
                    double hNow = F(x.E, "Health", x.Health), sNow = F(x.E, "Shield", 0);
                    double healedHere = effList.Where(h => h.kv.Value.Kind == KitEffectKind.Heal && h.kv.Value.Target == x.Id).Sum(h => healEff[h.i]);
                    double shieldLoss = Math.Max(0, x.Shield - sNow), taken = Math.Max(0, x.Health - hNow + healedHere) + shieldLoss;
                    var hearts = ctx.BuffsOn(x.Id).Where(b => b.TypeId == D.HeartsBuff.Id && b.Owner == a).ToList();
                    if (hearts.Count > 0 && taken > 0.001) { double f = D.HeartsBuff.Single("FortifyFactor"); credits.Add(new KeyValuePair<string, KitEffect>("HeartsBuff", new KitEffect { Kind = KitEffectKind.Heal, Source = a, Target = x.Id, Amount = (float)(taken * f / (1 - f)), Note = "fortify credit" })); }
                    bool cardShield = ctx.BuffsOn(x.Id).Any(b => b.TypeId == D.CardShieldBuff.Id && b.Owner == a);
                    bool shieldEnded = removedBy.Keys.Any(r => r.TypeId == D.CardShieldBuff.Id && Ref(r, "Target") == x.Id && Why(removedBy[r].Record) == "Expired");
                    if (cardShield && !shieldEnded && shieldLoss > 0.001) credits.Add(new KeyValuePair<string, KitEffect>("CardShieldBuff", new KitEffect { Kind = KitEffectKind.Heal, Source = a, Target = x.Id, Amount = (float)shieldLoss, Note = "absorb credit" }));
                }
            if (heals.Count > 0 || credits.Count > 0 || dsu > 0.001)
            {
                double ph = heals.Sum(kv => kv.Value.Amount) + credits.Sum(kv => kv.Value.Amount);
                var hc = heals.Concat(credits).Select(kv => kv.Key).Distinct().ToList();
                string hk = hc.Count == 0 ? "(none predicted)" : hc.Count == 1 ? hc[0] : "(mixed)";
                bool cloneHeal = heals.Any(kv => isClone(kv.Value.Target));
                bool ok = Math.Abs(dsu - ph) < Quant + 0.05 * credits.Count;   // credits come from 0.1-precision vitals
                string key = cloneHeal ? "heal(support, incl. clone)" : credits.Count > 0 && heals.Count == 0 ? "support(credit)" : credits.Count > 0 ? "heal(support, with credit)" : "heal(support)";
                Check(hk, key, ok, "t" + t.Number + " dSupport " + dsu.ToString("0.###") + " predicted " + ph.ToString("0.###") + " [" + string.Join(", ", heals.Concat(credits).Select(kv => kv.Key + "->" + kv.Value.Target + ":" + kv.Value.Amount.ToString("0.###") + "(" + kv.Value.Note + ")")) + "]");
                if (credits.Count > 0 && heals.Count == 0 && dsu > 0.001) Measure("support credit recorded/predicted", dsu / Math.Max(1e-3, ph));
            }
            c.Damage = dmg; c.Energy = en; c.Support = sup;
        }
        // shields on recipients (Showdown)
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Shield))
        {
            Char tc; if (!chars.TryGetValue(kv.Value.Target, out tc)) continue;
            double sh = F(tc.E, "Shield", 0), ds = sh - tc.Shield;
            Check(kv.Key, "shield", Math.Abs(ds - kv.Value.Amount) < 0.01 || Math.Abs(sh - kv.Value.Amount) < 0.01, "t" + t.Number + " dShield " + ds + " shield " + sh + " predicted +" + kv.Value.Amount);
        }

        // spawns: predicted Spawn vs recorded owned spawns of that type this tick
        var usedS = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Spawn))
        {
            var ef = kv.Value; string sname = Name(cat, ef.TypeId);
            var cands = spawnedOwned.Where(e => !usedS.Contains(e) && e.TypeId == ef.TypeId).ToList();
            EntityState m = null; double best = double.MaxValue;
            foreach (var e in cands) { var p = SpawnPos(e); double dist = p.HasValue ? V2.Dist(p.Value, ef.Position) : 0; if (dist < best) { best = dist; m = e; } }
            Check(kv.Key, "spawn:" + sname + (ef.Note == "image" || ef.Note == "prestige" ? "(" + ef.Note + ")" : ""), m != null, "t" + t.Number + " predicted " + sname + " (" + ef.Note + ") at " + ef.Position + "; recorded owned spawns: " + string.Join(",", spawnedOwned.Select(e => e.TypeName)));
            if (m == null) continue;
            usedS.Add(m);
            var mp = SpawnPos(m);
            if (mp.HasValue && V2.Len(ef.Position) > 0)
            {
                double err = V2.Dist(mp.Value, ef.Position); Measure(kv.Key + " spawn " + sname + " (" + ef.Note + ") position error (m)", err);
                Check(kv.Key, "spawnPos:" + sname + (ef.Note == "image" || ef.Note == "prestige" ? "(" + ef.Note + ")" : ""), err <= 0.25, "t" + t.Number + " recorded " + mp.Value + " predicted " + ef.Position + " err " + err.ToString("0.000"));
            }
            var md = Vec(m, "Direction");
            if (md.HasValue && V2.Len(ef.Direction) > 0.5f && ProjectileDef.IsProjectileFamily(cat.Get(m.TypeId)))
            {
                double ang = RetailGeometry.AngleDeg(md.Value, ef.Direction); Measure(kv.Key + " spawn " + sname + " (" + ef.Note + ") direction error (deg)", ang);
                Check(kv.Key, "spawnDir:" + sname + (ef.Note == "image" || ef.Note == "prestige" ? "(" + ef.Note + ")" : ""), ang <= 3, "t" + t.Number + " recorded " + md.Value + " predicted " + ef.Direction + " " + ang.ToString("0.0") + " deg");
            }
            if (ef.Amount > 0 && m.Has("Health")) Check(kv.Key, "spawnHealth:" + sname, Math.Abs(F(m, "Health", -1) - ef.Amount) < 0.01, "t" + t.Number + " recorded " + F(m, "Health", -1) + " predicted " + ef.Amount);
            if (ef.Duration > 0 && m.Has("Duration")) Check(kv.Key, "spawnDuration:" + sname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (!ef.Target.IsNone) Check(kv.Key, "spawnTarget:" + sname, Ref(m, "Target") == ef.Target, "t" + t.Number + " recorded " + Ref(m, "Target") + " predicted " + ef.Target);
        }
        // recall: recorded owned spawns of scripted-spawn types nobody predicted
        var spawnTypes = new HashSet<string>(StringComparer.Ordinal) { "TrickShotLeft", "TrickShotRight", "DuplicateTrickShotLeft", "DuplicateTrickShotRight", "TrickShotSingleProjectile", "StackedDeckLeft", "StackedDeckRight", "StackedDeckProjectile", "ThreeOfAKindProjectile",
            "GrandConjurationDuplicate", "MirrorImageThrow", "MirrorImage", "MirrorImageTextBuff", "ThePrestige", "ThePrestigeTextBuff", "PortalArea" };
        foreach (var e in spawnedOwned) { if (!spawnTypes.Contains(e.TypeName)) continue; Check("recall:spawn " + e.TypeName, "explained", usedS.Contains(e), "t" + t.Number + " " + e.TypeName + " at " + SpawnPos(e) + " not predicted"); }

        // buffs: predicted ApplyBuff / Knockback vs recorded owned buff spawns
        var used = new HashSet<EntityState>(); var matchedPairs = new HashSet<string>();
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Source) || !visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            { Char dc; if (chars.TryGetValue(ef.Target, out dc) && F(dc.E, "Health", 1) <= 0) { T.Add("(target killed by the hit)|" + kv.Key + " buff", true); continue; } }
            // two applications of one buff type on one target in the same tick (both cards of a volley, GC + LeadAstray catalyst): the BuffSystem
            // replaces the first in that tick, so the wire carries one spawn
            var pair = ef.TypeId + "/" + ef.Target;
            if (ef.Kind == KitEffectKind.ApplyBuff && matchedPairs.Contains(pair)) { T.Add("(same-tick reapplication)|" + kv.Key + " " + bname, true); continue; }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && !usedS.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + "(" + CharType(chars, ef.Target) + ")" + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m); matchedPairs.Add(pair);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition");
                if (tp.HasValue)
                {
                    Char tk; var p0 = chars.TryGetValue(ef.Target, out tk) ? CurrentPos(tk) : ef.Position - ef.Direction * ef.Amount;
                    var want = p0 + ef.Direction * ef.Amount;
                    var srcType = cat.Find(kv.Key); var spec = srcType != null ? KnockbackRules.For(srcType) : null;
                    if (spec != null && tk != null && spec.Type != null && spec.Type.Id == ef.TypeId)
                    {
                        var hit = new KnockbackHit { TargetPos = p0, OwnerPos = p0 - ef.Direction, SourceCenter = p0 - ef.Direction, SourceDirection = ef.Direction, OwnerAim = ef.Direction,
                            InputDirection = Vec(tk.E, "InputDirection") ?? default(Vector2), MovementSpeed = (float)F(tk.E, "MovementSpeed", 0) };
                        Vector2 kdir; float kdur; KnockbackRules.Plan(spec, hit, out want, out kdur, out kdir);
                    }
                    Measure(kv.Key + " knockback TargetPosition error without input influence (m)", V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount));
                    double err = V2.Dist(tp.Value, want); Measure(kv.Key + " knockback TargetPosition error (m)", err);
                    Measure(kv.Key + " knockback |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00") + " (" + ef.Note + ")");
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || usedS.Contains(e) || spawnTypes.Contains(e.TypeName) || NotPredicted.Contains(e.TypeName)) continue;
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + "(" + CharType(chars, Ref(e, "Target") ?? default(EntityId)) + ") ability " + abn);
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // consumption: predicted RemoveBuff vs recorded removal; recorded early StackedDeckBuff removals recalled
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            bool rec = removedBy.Keys.Any(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec, "t" + t.Number + " predicted consume of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
        }
        foreach (var kv in removedBy)
        {
            var e = kv.Key; if (e.TypeId != D.StackedDeckBuff.Id) continue;
            if (Why(kv.Value.Record) != "Broken") continue;
            bool pred = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveBuff && x.Value.TypeId == e.TypeId && x.Value.Target == Ref(e, "Target"));
            Check("recall:consume " + e.TypeName, "explained", pred, "t" + t.Number + " recorded consumption of " + e.TypeName + " on " + Ref(e, "Target"));
        }
        // research: SheepTrickDebuff end kinds, ArcaneCatalyst sources
        foreach (var kv in removedBy.Where(x => x.Key.TypeId == D.SheepTrickDebuff.Id)) T.Add("SheepTrickDebuff (end kind)|" + Why(kv.Value.Record), true);
    }

    static Vector2? SpawnPos(EntityState e) { return Vec(e, "StartPosition") ?? Vec(e, "SpawnPosition") ?? Vec(e, "Position") ?? Vec(e, "TargetPosition"); }
    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    // object, family, decision (script | promote | exception | generic), mechanism, check prefixes (';')
    static readonly string[][] KitTable = {
        new[]{"TrickShotSpawn","(none)","script","never on the wire (synthesised from the volley); composition Left+Right (SpawnOffset 0.8), StackedDeck +StackedDeckProjectile (buff consumed), MirrorImage copy (Single / StackedDeck pair), ThePrestige DuplicateTrickShot pair; clones aim at the cursor","TrickShotSpawn;recall:spawn TrickShotLeft;recall:spawn TrickShotRight;recall:spawn StackedDeckProjectile;recall:spawn TrickShotSingleProjectile;recall:spawn StackedDeckLeft;recall:spawn StackedDeckRight;recall:spawn DuplicateTrickShotLeft;recall:spawn DuplicateTrickShotRight"},
        new[]{"TrickShotLeft","Projectile","script","flight = Projectile (SidePositionCurve, PriorityCollision); enemy Damage 6 + EnergyGain 3; ally Healing 5 + HeartsBuff + floor(3*healed/5); SelfHealing 2","TrickShotLeft"},
        new[]{"TrickShotRight","Projectile","script","same script (mirrored SidePositionCurve)","TrickShotRight"},
        new[]{"TrickShotSingleProjectile","Projectile","script","MirrorImage copy: same script, per-type constants (no Damage/SelfHealing, EnergyGain 0)","TrickShotSingleProjectile"},
        new[]{"DuplicateTrickShotLeft","Projectile","script","ThePrestige copy (IsDuplicate, IsUltimate): same script; may hit Zander (OwnerCollisionFilter)","DuplicateTrickShotLeft"},
        new[]{"DuplicateTrickShotRight","Projectile","script","ThePrestige copy: same script","DuplicateTrickShotRight"},
        new[]{"StackedDeckProjectile","Projectile","script","StackedDeck extra card from the owner: same script","StackedDeckProjectile"},
        new[]{"StackedDeckLeft","Projectile","script","StackedDeck MirrorImage pair: same script","StackedDeckLeft"},
        new[]{"StackedDeckRight","Projectile","script","StackedDeck MirrorImage pair: same script","StackedDeckRight"},
        new[]{"ThreeOfAKindProjectile","Projectile","script","ThreeOfAKind extra Prestige card: same script (no v410 evidence)","ThreeOfAKindProjectile"},
        new[]{"HeartsBuff","Effects","script","ally fortify buff (FortifyFactor 0.15 Effects fold, Ticks LastTick 4 s) applied by the card script; HeartRestoration heal unverified","recall:HeartsBuff;HeartsBuff"},
        new[]{"GrandConjuration","Projectile","script","pierce/bounce = Projectile; per enemy n: Damage 28*0.6^n, EnergyGain round(10*0.6^n), ArcaneCatalyst, knockback 0.6/0.15 along flight; Prestige duplicate spawn","GrandConjuration"},
        new[]{"GrandConjurationDuplicate","Projectile","script","ThePrestige copy (IsDuplicate): same hit script without energy","GrandConjurationDuplicate;recall:spawn GrandConjurationDuplicate"},
        new[]{"ArcaneCatalyst","Effects","exception","debuff 2.5 s applied by GrandConjuration / LeadAstray; AmplifyFactor 0.15: Zander hits x1.15 (ZanderData.Dmg) and other attackers' extra 15% credited to his Damage stat","recall:ArcaneCatalyst;ArcaneCatalyst"},
        new[]{"SheepTrick","Strikes","script","throw landing (removal) : enemies within Radius 1.75 -> SheepTrickDebuff 2.2 s, EnergyGain 6 per target","SheepTrick"},
        new[]{"SheepTrickDebuff","Effects","script","polymorph (BuffSystem Duration + DestroyOnDamage 20); LeadAstray ArcaneCatalyst on break","recall:SheepTrickDebuff;SheepTrickDebuff"},
        new[]{"MirrorImageMoveBuff","Movement","script","TravelBuff = Movement; landing: MirrorImageThrow at StartPosition","MirrorImageMoveBuff;recall:spawn MirrorImageThrow"},
        new[]{"MirrorImageThrow","Strikes","script","Throw (0 flight, removed spawn+1): MirrorImage (Health 30, Duration 4) + MirrorImageTextBuff; StackedDeck buff on the owner","MirrorImageThrow;recall:spawn MirrorImage;recall:spawn MirrorImageTextBuff;recall:StackedDeckBuff"},
        new[]{"MirrorImage","Effects","script","clone ledger for volleys; spawn knockback KnocbackRadius 2 (1.2/0.2, switch); Living target of cards","MirrorImage"},
        new[]{"StackedDeckBuff","Effects","script","rite buff (Duration 3) from MirrorImageThrow; consumed by the next volley","recall:consume StackedDeckBuff"},
        new[]{"ThePrestigeThrow","Strikes","script","Throw (0 flight): ThePrestige (Health 50, Duration 6) + ThePrestigeTextBuff at TargetPosition","ThePrestigeThrow;recall:spawn ThePrestige;recall:spawn ThePrestigeTextBuff"},
        new[]{"ThePrestige","Effects","script","clone ledger: copies Trick Shot (DuplicateTrickShot pair), Grand Conjuration (duplicate); spawn knockback 2/0.3 within KnocbackRadius 2","ThePrestige"},
        new[]{"PortalThrow","Strikes","script","Throw 0.1 s: PortalArea at TargetPosition","PortalThrow;recall:spawn PortalArea"},
        new[]{"PortalArea","(none)","script","occupancy: nearest unvisited ally within Radius 1.6 -> PortalBuff; inactive 1.2 s after each entry","PortalArea;recall:PortalBuff"},
        new[]{"PortalBuff","Movement","script","TravelBuff (Movement exception: PreWait 1 s); landing: Showdown CardShieldBuff + Shield 12","PortalBuff"},
        new[]{"CardShieldBuff","Effects","generic","shield buff (Duration 3, MaxShield 40); amount from the Showdown Shield effect; absorbed damage credited to Support","recall:CardShieldBuff;CardShieldBuff"},
        new[]{"RabbitFormBuff","Effects","script","self haste 0.8 (Effects fold); spawn knockback 2/0.2 within KnockbackRadius 2.5","RabbitFormBuff"},
        new[]{"PoofExplosion","(none)","script","Poof rite explosion: Damage 15 + Stun 0.75 within 2.2 (no v410 evidence)","PoofExplosion"},
        new[]{"PoofExplosionUltimate","(none)","script","Poof rite (Prestige): Damage 20 + Stun 1 within 2.5 (no v410 evidence)","PoofExplosionUltimate"},
    };

    static readonly string[][] OtherObjects = {
        new[]{"TrickShotAbility","Cast","generic","cast pipeline (CastObject TrickShotSpawn)"},
        new[]{"GrandConjurationAbility","Cast","generic","cast pipeline"},
        new[]{"MirrorImageAbility","Cast","generic","cast pipeline (CastObject MirrorImageMoveBuff)"},
        new[]{"PortalAbility","Cast","generic","cast pipeline (CastObject PortalThrow)"},
        new[]{"SheepTrickAbility","Cast","generic","cast pipeline"},
        new[]{"RabbitFormAbility","Cast","generic","cast pipeline (CastObject RabbitFormBuff)"},
        new[]{"SpotlightAbility","Cast","generic","EX Grand Conjuration slot; no v410 casts"},
        new[]{"ThePrestigeAbility","Cast","generic","ultimate (EnergyCost 100)"},
        new[]{"PortalRecastAbility","Cast","exception","recast slot swap via PortalArea RecastBuff (not in v410)"},
        new[]{"PortalRecastBuff","Effects","exception","RecastBuff; no v410 evidence"},
        new[]{"PortalRecast","(none)","exception","recast object (MoveIllusionType PortalIllusionBuff): moves the MirrorImage through the portal; no v410 evidence"},
        new[]{"PortalIllusionBuff","Movement","exception","clone TravelBuff through the portal (UseOwnerStartPosition); no v410 evidence"},
        new[]{"IllusionHideBuff","Effects","generic","presentation; no v410 evidence"},
        new[]{"PortalBuffExtended","Movement","generic","AroundTheWorld variant TravelBuff (MaxRange 9.6); PortalBuffScript drives its landing"},
        new[]{"PortalAroundTheWorldAbility","Cast","generic","Rites slot swap"},
        new[]{"PortalAroundTheWorldThrow","Strikes","script","PortalThrowScript (MaxRange 10.8)"},
        new[]{"SpotlightThrow","Strikes","generic","EX throw: knockback 2.25/0.35 + Slow 1.5 in Radius 2.2 (data vocabulary); SpotlightArea spawn; no v410 casts"},
        new[]{"SpotlightArea","(none)","generic","Ticks healing area (Healing 6 / 4 ticks, Radius 2.2); no v410 evidence"},
        new[]{"MindgameAbility","Cast","generic","EX slot of Mirror Image in older data; no v410 casts"},
        new[]{"MindgameThrow","Strikes","exception","Mindgame clone spawner (MindgameIllusion2); no v410 evidence"},
        new[]{"MindgameMoveBuff","Movement","exception","TravelBuff with AreaRadius damage; no v410 evidence"},
        new[]{"MindgameMoveBuffSelf","Movement","exception","self variant; no v410 evidence"},
        new[]{"MindgameIllusion2","Effects","exception","MirrorImage subtype; CloneScript-compatible; no v410 evidence"},
        new[]{"MirrorImageTextBuff","Effects","generic","presentation buff on the clone; spawned by MirrorImageThrowScript (spawn checks)"},
        new[]{"ThePrestigeTextBuff","Effects","generic","presentation buff on the clone; spawned by ThePrestigeThrowScript (spawn checks)"},
        new[]{"SheepTrickTheBigStageAbility","Cast","generic","TheBigStage slot swap"},
        new[]{"SheepTrickTheBigStage","Strikes","script","SheepTrickScript (Radius 1.925)"},
        new[]{"RabbitKickAbility","Cast","generic","BunnyHop slot swap"},
        new[]{"RabbitKick","Movement","exception","Dash with launch (LaunchSpell RabbitKickLaunch), wall stun; no v410 evidence"},
        new[]{"RabbitKickLaunch","Movement","exception","TravelBuff launch on the kicked target; no v410 evidence"},
        new[]{"ArcaneSurge","Projectile","generic","Old\\ArcaneSurge (unused kit generation; not in the v410 loadout)"},
        new[]{"ArcaneSurgeDuplicate","Projectile","generic","Old\\ArcaneSurge"},
        new[]{"ArcaneSurgeSelfKnockback","Movement","generic","Old\\ArcaneSurge"},
        new[]{"ArcaneSurgeAbility","Cast","generic","Old\\ArcaneSurge"},
    };
    static readonly string[][] RiteTable = {
        new[]{"StackedDeckUpgrade","script","TrickShotSpawnScript (+StackedDeckProjectile, consume) + MirrorImageThrowScript (StackedDeckBuff 3 s) + image StackedDeck pair"},
        new[]{"ShowdownUpgrade","script","PortalBuffScript: CardShieldBuff + ShieldValue 12 on landing"},
        new[]{"PhantasmagoriaUpgrade","script","MirrorImageThrowScript: clone Health +12, Duration +2"},
        new[]{"LastingFormUpgrade","script","SheepTrickScript: +BonusDuration 0.5 vs Catalyst carriers (unverified)"},
        new[]{"BunnyHopUpgrade","generic","Rites slot swap RabbitForm -> RabbitKick"},
        new[]{"AceUpTheSleeveUpgrade","exception","Grand Conjuration cooldown -6 s on a portal travel (CooldownReduction; cooldowns are not on the wire)"},
        new[]{"AwestruckUpgrade","script","GrandConjurationScript: BuffType 2046833332 for 1.7 s per hit"},
        new[]{"PoofUpgrade","script","PoofScript (explosion object); clone end -> explosion spawn is a host CreateObject (unverified)"},
        new[]{"LeadAstrayUpgrade","script","SheepTrickDebuffScript: ArcaneCatalyst on break"},
        new[]{"LateToTheShowUpgrade","script","PortalBuffScript: haste BuffType 2 s (unverified)"},
        new[]{"TheBigStageUpgrade","generic","Rites slot swap + AreaBonusFactor (Rites library)"},
        new[]{"HeartRestorationUpgrade","script","HeartsBuffScript: Healing 4 on LastTick (unverified)"},
        new[]{"ThreeOfAKindUpgrade","script","TrickShotSpawnScript: Prestige ExtraProjectile (unverified)"},
        new[]{"AroundTheWorldUpgrade","generic","Rites slot swap Portal -> PortalAroundTheWorld (+RangeBonus)"},
        new[]{"ArcaneShenanigansUpgrade","generic","Projectile library bounce (BounceDirections 16) + Rites RangeFactor 0.15 (GrandConjuration 11.5)"},
        new[]{"TransformationSicknessUpgrade","exception","SheepTrickDebuff slow 0.2 after the polymorph (Effects; no v410 evidence)"},
    };

    static readonly List<string> Findings = new List<string> {
        "Identity: the roster ledger's Zander id 1496688063 is the Character row MirrorMage (Characters\\MirrorMage); its TrickShotAbility 1987108759 -> CastObject TrickShotSpawn 891995199 (ledger castObject). Only 261124-053721 has a MirrorMage in v410: four champion entities (26:1, 385:2, 395:4, 465:5), one loadout ArcaneShenanigans, LeadAstray, Showdown, StackedDeck, Poof (each round's BattleriteStateSystem is on the wire; no rite set was assumed).",
        "Release coverage: every Zander-owned spawn type in the recording is driven by a kit script or matched as a scripted spawn: TrickShotLeft/Right 338 volleys, TrickShotSingleProjectile 38, StackedDeckProjectile/Left/Right 20 each, DuplicateTrickShotLeft/Right 42, GrandConjuration 28 (+7 Prestige duplicates), MirrorImageMoveBuff/Throw/MirrorImage 20, ThePrestigeThrow/ThePrestige 8, PortalThrow/PortalArea/PortalBuff 16, SheepTrick 23 (11 polymorphs), RabbitFormBuff 1. TrickShotSpawn is never sent; the gate synthesises it from the volley (spawn:TrickShotLeft/Right 338/338, StartPosition error 0.008 m median).",
        "Trick Shot hit (per-type constants, measured): enemy Damage 6 + EnergyGain 3; ally Healing 5 + HeartsBuff (4 s) + floor(3 x healed / 5) energy; SelfHealing 2 on any hit. TrickShotSingleProjectile (MirrorImage copy) has no Damage/Healing of its own and inherits them from ParentSpell TrickShotLeft (damage 4/4, heals 6/7), EnergyGain 0 and no self heal. DuplicateTrickShot (ThePrestige copy) is a full card: energy 3, self heal 2, and it can hit and heal Zander (its Owner is the Prestige, so the Projectile component's owner exclusion skips the clone, not Zander).",
        "Energy, HeartsBuff, ArcaneCatalyst and the polymorph apply only to characters: hits on RiteOfBonesObject / clones deal damage (Damage stat) but give no energy and no debuff (TrickShot energy 54/55 + 36/39 with the rule; GC catalyst on a rite object never spawned; SheepTrick on a RiteOfBonesObject never spawned).",
        "Both cards of a volley often hit the same ally on one tick: the wire carries one HeartsBuff (65 same-tick reapplications are collapsed and not scored); the same holds for GC + LeadAstray catalysts on one tick.",
        "Clone volleys: a live MirrorImage copies every Trick Shot volley (TrickShotSingleProjectile, or the StackedDeckLeft/Right pair while StackedDeckBuff lives: 20/20); a live ThePrestige fires the DuplicateTrickShotLeft/Right pair (42/42) and a GrandConjurationDuplicate (7/7). Cards start at the clone pose + 0.8 along the aim (0.003 m median). They aim at the owner's cursor point: direction error 3.2 deg (image) / 5.5 deg (Prestige) / 4.2 deg (GC duplicate) median with pose + AimDirection x AimLength from the replay; the implied cursor distance is 0-1 m short of the synced AimLength, so the exact cursor (client input) is not recoverable from the recording - spawnDir rows fail at a 3 deg tolerance for that reason, not for the composition.",
        "StackedDeck: MirrorImageThrow's removal grants StackedDeckBuff (Duration 3) on the owner; the next volley adds StackedDeckProjectile and the image pair and consumes the buff (consume 20/20, recalled consumptions 20/20).",
        "Grand Conjuration: per pierced enemy n: Damage 28 x 0.6^n, EnergyGain round(10 x 0.6^n) (original only), ArcaneCatalyst, Knockback 0.6 / 0.15 along the current flight direction (TargetPosition 0.021 m median with KnockbackRules input influence, 15/15). Pierce contacts come from the synced Targets list (+ removal LastTargetHit); the ArcaneShenanigans bounce/redirect is the Projectile library (flight checks 'other(consistent)' 17/18).",
        "ArcaneCatalyst AmplifyFactor 0.15: Zander's own hits on a carrier are x1.15, and other attackers' damage on a carrier of his Catalyst raises his Damage stat by the extra 15% (taken x 0.15 / 1.15; 14 of 15 '(none predicted)' damage rises explained). With CatalystAmplifies off 12 damage rows fail.",
        "Support stat = effective heals + damage prevented by his HeartsBuff (FortifyFactor 0.15: taken x 0.15 / 0.85) + damage absorbed by his Showdown CardShieldBuff (support credit recorded/predicted 1.00 median over 113 ticks; 103/108 HeartsBuff credit rows).",
        "Sheep Trick lands on the throw's removal tick (post-move poses): enemies within Radius 1.75 + body get SheepTrickDebuff 2.2 s and Zander gains EnergyGain 6 per target (10/10, energy 6/6). LeadAstray applies ArcaneCatalyst when the polymorph ends for any reason - broken by damage (payload empty) or expired (9/9).",
        "Mirror Image: MirrorImageMoveBuff's removal spawns MirrorImageThrow at the travel StartPosition (20/20, 0 m); the throw's removal spawns MirrorImage (Health 30, Duration 4, Target = owner) + MirrorImageTextBuff (20/20). ThePrestigeThrow spawns ThePrestige (Health 50, Duration 6) at TargetPosition (8/8). Neither clone knocks anyone back on spawn although both carry KnocbackRadius/Knockback constants (0 Knockback spawns in 2 + 3 spawns with an enemy inside; switches ImageSpawnKnockback / PrestigeSpawnKnockback off).",
        "Poof: an ending ThePrestige explodes (PoofExplosionUltimate: Damage 20 + Stun 1 s within 2.5): t8645 Stun on 380:2 and +20 Damage (1/1). The explosion object itself is not sent.",
        "Portal: PortalThrow's removal spawns PortalArea at TargetPosition (16/16, 0.009 m); from the tick after it opens the nearest unvisited ally within Radius 1.6 + body gets PortalBuff, then the area is inactive for 1.2 s (15/16; one entry predicted a tick early). Showdown: PortalBuff's landing gives CardShieldBuff + Shield 12 (16/16 buffs, 16/16 shields).",
        "Rabbit Form: RabbitFormBuff applies its BuffType HeartsBuff on Zander and knocks back enemies within 2.5 m by 2 m / 0.2 s (1/1).",
        "Residuals: 64 '(none predicted)' energy rises are warmup volleys before t2051 whose cards are not on the wire; flight misses are the Projectile component's (TrickShot hit 196/203, rangeEnd 121/126); one GC hit lands a tick before its Targets list update (t13998/9).",
    };
    static readonly string[] LibraryRequests = {
        "KitApi/IKitContext: AimLengthOf(champion) or a host-filled cast-object AimPoint (cursor = pose + AimDirection x AimLength). Clone volleys (MirrorImage / ThePrestige Trick Shot, Prestige Grand Conjuration duplicate) aim at the cursor point; the gate seeds State \"AimPoint\" on the spawner.",
        "KitApi: a clone/object query (IKitContext.ObjectsOwnedBy(owner, typeId) with poses) so volleys find the owner's MirrorImage / ThePrestige without the kit-side ledger (ZanderData.Clones).",
        "KitApi: hook for pierce contacts (OnHit is called per new entry of the projectile's synced Targets list by this gate; MatchSim's Projectile component must report every pierced character in order).",
        "KitApi: documented removal-reason vocabulary for OnRemoved (\"Interrupted\", \"Replaced\", \"TargetGone\", \"LastTick\", \"Expired\", \"Wall\", \"Broken\" = early removal without payload such as DestroyOnDamage).",
        "KitApi: KitEffectKind.Spawn needs the spawned object's init values (Health, Duration, Target) as named fields; the kit uses Amount = Health and Duration = Duration for clones.",
        "MatchSim: TrickShotSpawn (spawner, never sent) is expanded by MatchSim's generic Projectile* constant rule from the owner pose; replace it with the kit script (volley composition depends on StackedDeckBuff and live clones).",
        "Effects/DamageResolver: ArcaneCatalyst AmplifyFactor as an incoming-damage modification of the carrier (the kit multiplies in ZanderData.Dmg behind the CatalystAmplifies switch).",
        "Vitals: Support stat = effective heals (incl. heals on clones) + shield absorption (Showdown CardShield).",
        "Build: MatchSim loads every bin/DataHost.Kits.*.dll; this build writes to a temp name and moves into place.",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(';');
            var keys = T.C.Keys.Where(k => prefixes.Any(p => k.StartsWith(p + "|", StringComparison.Ordinal))).ToList();
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string dec = row[2] == "script" ? "scripted" : row[2];
            string status = n == 0 ? dec + ", no v410 checks" : 100.0 * p2 / n >= 95 ? dec + ", gated" : dec + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(28) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "p10", Math.Round(l[(int)(l.Count * 0.1)], 3) }, { "p25", Math.Round(l[(int)(l.Count * 0.25)], 3) }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p75", Math.Round(l[(int)(l.Count * 0.75)], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = ZanderKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(ZanderKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(") && !kv.Key.Contains("(end kind)")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(") && !kv.Key.Contains("(end kind)")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Zander kit scripts (dataserver/Kits/Zander; retail folder Characters\\MirrorMage, champion type MirrorMage 1496688063) replay-seeded against every v410 recording with a MirrorMage. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; projectile hits use the recorded removal Target, Grand Conjuration pierce hits the synced Targets list." },
            { "summary", new Dictionary<string, object> { { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table },
            { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] } }).ToList() },
            { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "decision", r[2] }, { "evidence", r[3] } }).ToList() },
            { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes (they count in allAttributed, not in the kit table); recall:* rows count recorded Zander-owned spawns / consumptions explained by a prediction on the same tick; '(end kind)' rows are counts." } };
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        foreach (var kv in T.C.Where(k => k.Key.StartsWith("("))) Out.WriteLine("  " + kv.Key + " " + kv.Value[1] + "/" + kv.Value[0]);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"] + " n=" + kv.Value.Count);
        Out.WriteLine("wrote " + outPath);
    }

    static string Pretty(string json)
    {
        var sb = new StringBuilder(); int ind = 0; bool q = false;
        for (int i = 0; i < json.Length; i++)
        {
            char ch = json[i];
            if (ch == '"' && (i == 0 || json[i - 1] != '\\')) q = !q;
            if (q) { sb.Append(ch); continue; }
            switch (ch)
            {
                case '{': case '[': sb.Append(ch); sb.Append('\n'); ind++; sb.Append(' ', ind * 2); break;
                case '}': case ']': sb.Append('\n'); ind--; sb.Append(' ', ind * 2); sb.Append(ch); break;
                case ',': sb.Append(ch); sb.Append('\n'); sb.Append(' ', ind * 2); break;
                case ':': sb.Append(": "); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }
}
