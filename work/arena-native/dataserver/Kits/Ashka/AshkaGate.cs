// AshkaGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...]
// Replay-seeded gate for the Ashka kit scripts (Kits/Ashka/AshkaKit.cs) on every v410 recording with an Igniter.
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Ashka-owned object a script
// drives (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnRemoved like MatchSim would, and
// compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Ashka vs her Damage stat rise (shield-absorbed damage counts, as DamageResolver does)
//   energy   : predicted EnergyGain vs her Energy rise (ticks where Energy fell = EX spend are skipped)
//   buffs    : predicted ApplyBuff (target, type) vs recorded buff spawns on that target this tick (both directions)
//   knockback: predicted Knockback vs recorded spawn (Duration exact, TargetPosition distance)
//   spawns   : predicted Spawn (channel projectiles, trail areas, rebound) vs recorded Ashka-owned spawns (tick, start position)
//   removals : predicted RemoveSelf / RemoveBuff vs recorded removals this tick
//   shield   : predicted Shield grant vs her Shield rise
//   flight   : Projectile component (replay seed: StartPosition/Direction/Range) removal tick/kind/target vs recorded
//   contact  : MoltenFist first-contact tick (host Displacement.FindContact on the recorded dash path) vs recorded rebound tick
// Character poses: scripts see the previous tick's poses (pre-move). OnRemoved runs after the tick's motion (post-move owner pose).
// Report: outputs/Data host - Ashka kit gate.json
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
using DataHost.Kits.Ashka;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class AshkaGate
{
    static TextWriter Out;
    static readonly string[] V410 = { "261124-053721", "261124-055058", "261124-060238", "261126-032744", "260623-093850" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static int Main(string[] args)
    {
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        System.Threading.Thread.CurrentThread.CurrentCulture = Inv;
        string root = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        RetailPaths.GameRoot = root; RetailBoot.Install(); RetailRuntime.Install(root);
        return Run(args, root);
    }

    // ------------------------------------------------------------ replay field helpers
    static EntityId? Ref(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; var m = IdRx.Match(v.ToString()); if (!m.Success || m.Groups[1].Value == "0") return null; return new EntityId(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)); }
    static EntityId? RefField(RemovalField f) { var m = IdRx.Match(f.Value.ToString()); if (!m.Success || m.Groups[1].Value == "0") return null; return new EntityId(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)); }
    static double F(EntityState e, string f, double def = double.NaN)
    {
        GameValue v; if (!e.TryGet(f, out v)) return def;
        try { switch (v.Type) { case GameValueType.Float: { float x = v; return x; } case GameValueType.Int: { int x = v; return x; } case GameValueType.Bool: { bool x = v; return x ? 1 : 0; } } } catch { }
        return def;
    }
    static Vector2? Vec(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; var m = VecRx.Match(v.ToString()); if (!m.Success) return null; return new Vector2(float.Parse(m.Groups[1].Value, Inv), float.Parse(m.Groups[2].Value, Inv)); }
    static int TypeRef(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return 0; var m = NumRx.Match(v.ToString()); return m.Success ? int.Parse(m.Value) : 0; }
    static EntityId Id(EntityState e) { return new EntityId(e.Index, e.Generation); }

    // ------------------------------------------------------------ tallies
    sealed class Tally
    {
        public readonly SortedDictionary<string, int[]> C = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        public void Add(string k, bool pass) { int[] c; if (!C.TryGetValue(k, out c)) C[k] = c = new int[2]; c[0]++; if (pass) c[1]++; }
        public int N(string prefix) { return C.Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(kv => kv.Value[0]); }
        public int P(string prefix) { return C.Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(kv => kv.Value[1]); }
        public object Json() { return C.ToDictionary(kv => kv.Key, kv => (object)new Dictionary<string, object> { { "n", kv.Value[0] }, { "pass", kv.Value[1] }, { "rate", Rate(kv.Value[1], kv.Value[0]) } }); }
    }
    static object Rate(int p, int n) { return n == 0 ? (object)null : Math.Round(100.0 * p / n, 2); }
    static readonly Tally T = new Tally();
    static string Rec = "";
    static readonly Dictionary<string, List<string>> Fails = new Dictionary<string, List<string>>();
    static void Check(string obj, string check, bool pass, string detail = null)
    {
        T.Add(obj + "|" + check, pass);
        if (!pass && detail != null) { detail = Rec + " " + detail; List<string> l; if (!Fails.TryGetValue(obj + "|" + check, out l)) Fails[obj + "|" + check] = l = new List<string>(); if (l.Count < 10) l.Add(detail); }
    }
    static readonly SortedDictionary<string, List<double>> Dist = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
    static void Measure(string k, double v) { List<double> l; if (!Dist.TryGetValue(k, out l)) Dist[k] = l = new List<double>(); l.Add(v); }

    // ------------------------------------------------------------ mirrors
    sealed class Char
    {
        public EntityState E; public EntityId Id; public int Team; public float Radius = 0.5f;
        public Vector2 Pos, PrevPos; public bool HasPos, HasPrev;
        public double Health, Shield, Energy, Damage; public bool HaveStats;
        public bool Dead, UnHitable, Dummy;
        public List<KeyValuePair<string, KitEffect>> Pending = new List<KeyValuePair<string, KitEffect>>();
        public bool Visible { get { var m = E.Movement; return m != null && m.LastSnapshotHadPosition && m.IsInLineOfSight; } }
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
        public bool TryPosition(EntityId id, out Vector2 p) { Char c; p = default(Vector2); if (!Chars.TryGetValue(id, out c)) return false; if (PostMove && c.E.Movement != null && c.E.Movement.HasPosition) { p = c.E.Movement.Position; return true; } if (c.HasPos) { p = c.Pos; return true; } return false; }
        public Vector2? AimOf(EntityId c) { Vector2 v; return Aim.TryGetValue(c, out v) ? v : (Vector2?)null; }
        public void Emit(KitEffect e) { Effects.Add(e); }
    }
    sealed class Live
    {
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Projectile P; public bool Hit; public EntityId Owner;
        public Displacement Dash;
    }

    static int Run(string[] args, string root)
    {
        var replays = V410;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Ashka kit gate.json");

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        AshkaKit.Install(cat);
        var D = AshkaKit.Data;
        var igniterTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(@"Characters\Igniter", StringComparison.Ordinal)).Select(t => t.Id));
        var replayInfo = new List<object>();

        foreach (var rn in replays)
        {
            var file = Directory.GetFiles(RetailPaths.Replays, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn));
            if (file == null) { Out.WriteLine("missing " + rn); continue; }
            var hdr = ReplayReader.ReadHeader(file); Rec = rn;
            var map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12");
            map.SetCollision(MapGeometry.SpawnBlock, false);   // spawn gates open during rounds (projectile spec 4); solid alcove walls not split here
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, NetworkSchema.Default).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, NetworkSchema.Default);
            var chars = new Dictionary<EntityId, Char>(); var ashka = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();   // object -> Ashka champion
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            int ticks = 0, objects = 0;
            foreach (var t in w.Ticks())
            {
                ticks++;
                ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                // --- character registry and pre-move views (previous tick's poses)
                foreach (var e in t.Spawned)
                    if (e.Has("Health") && e.Has("MaxHealth"))
                    {
                        RetailState rs; var ct = cat.Get(e.TypeId);
                        var c = new Char { E = e, Id = Id(e), Dummy = e.TypeName == "ArenaDummy", Radius = ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                        if (e.TypeName == "Igniter") ashka.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, Team = c.Team, Position = c.HasPos ? c.Pos : c.PrevPos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (ashka.Count == 0) { Advance(chars, t); continue; }
                // rites (BattleriteStateSystem owned by an Igniter)
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !ashka.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                // seeded aim: direction of an Ashka projectile spawned this tick, else keep the last one
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner"); var dir = Vec(e, "Direction");
                    if (o != null && ashka.Contains(o.Value) && dir.HasValue && ProjectileDef.IsProjectileFamily(cat.Get(e.TypeId))) ctx.Aim[o.Value] = V2.Norm(dir.Value);
                }

                // --- observations this tick
                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner");
                    if (o == null) continue;
                    EntityId champ;
                    if (ashka.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                foreach (var e in t.Updated) { Live lu; if (live.TryGetValue(e, out lu) && lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e, lu.O.Type); }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // 1. OnTick for objects live before this tick (Ticks, channels, areas)
                foreach (var l in live.Values.ToList()) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                // 2. new objects: OnSpawn + OnTick
                foreach (var e in spawnedOwned)
                {
                    var type = cat.Get(e.TypeId); var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (ProjectileDef.IsProjectileFamily(type) && igniterTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live, s);
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e, type);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++;
                    if (type.Name == "FireWallLine") WallLines.Add(ko);
                    if (type.Name == "MoltenFist" || type.Name == "MoltenFistMachPunch")
                    {
                        Char oc; var tp = Vec(e, "TargetPosition");
                        if (chars.TryGetValue(champ, out oc) && tp.HasValue)
                        { l.Dash = Displacement.FromState(DisplacementDef.For(type), t.Ms, oc.HasPos ? oc.Pos : oc.PrevPos, tp.Value, (float)F(e, "Duration", 0.3)); l.Dash.Team = ko.Team; l.Dash.Target = champ; ko.State["Direction"] = l.Dash.Direction; }
                    }
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts: projectile flights (component) and recorded projectile hits, MoltenFist dash contact
                foreach (var l in live.Values.ToList())
                {
                    if (l.P != null && !l.P.Removed) { var gw = ctx; l.P.Tick(gw); }
                    if (l.Dash != null && l.O != null && !l.Hit)
                    {
                        Char oc; if (!chars.TryGetValue(l.Owner, out oc) || !oc.HasPos) continue;
                        if (t.Ms <= l.O.SpawnMillis) continue;
                        int ci = DashContactPrevStep ? (oc.HasPrev ? l.Dash.FindContact(oc.PrevPos, oc.Pos, ctx.Views) : -1) : l.Dash.FindContact(oc.Pos, CurrentPos(oc, t), ctx.Views);
                        if (ci >= 0) { l.Hit = true; ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, ctx.Views[ci], ctx.Views[ci].Position); l.O.Scratch["contactTick"] = t.Number; }
                    }
                }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    if (l.P != null) ScoreFlight(l, rem, t, chars);
                    if (l.O == null) continue;
                    var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target");
                    if (tf != null && l.P != null)
                    {
                        var tid = RefField(tf); var view = ctx.Views.FirstOrDefault(v => tid.HasValue && v.Id == tid.Value);
                        if (tid.HasValue && view.Id == tid.Value) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                    }
                }
                // 4. post-move: OnMoved for live objects, then removals (post-move owner pose)
                ctx.PostMove = true;
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    if (l.O != null)
                    {
                        var rem = kv.Value.Record; string why = rem.Fields.Any(f => f.Name == "Interrupted") ? "Interrupted" : rem.Fields.Any(f => f.Name == "LastTick") ? "LastTick" : rem.Fields.Count == 0 ? "Expired" : "Other";
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                        if (l.Dash != null) ScoreContact(l, rem, t, spawnedOwned);
                    }
                    if (l.O != null) WallLines.Remove(l.O);
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, ashka, chars, spawnedOwned, spawnedBuffs, removedBy, buffEnt, owned, cat, D);
                // 6. mirrors
                foreach (var r in t.Removed)
                {
                    if (r.Final == null) continue; KitBuffView bv;
                    if (buffEnt.TryGetValue(r.Final, out bv)) { buffEnt.Remove(r.Final); List<KitBuffView> lst; if (buffs.TryGetValue(bv.Target, out lst)) lst.RemoveAll(x => x.Id == bv.Id); }
                }
                foreach (var e in t.Spawned)
                {
                    var tg = Ref(e, "Target"); if (tg == null || !e.Has("Duration")) continue;
                    var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0) };
                    buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                }
                foreach (var e in spawnedOwned) { var s = KitRegistry.Get(e.TypeId); if (s == null && !live.ContainsKey(e)) continue; }
                Advance(chars, t);
            }
            Out.WriteLine(rn + ": Ashka " + string.Join(",", ashka) + " ticks " + ticks + " scripted objects " + objects);
            replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "igniters", ashka.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    /// <summary>Host rule (measured): a dash tests contacts at the start of a tick along the step it took on the previous tick.</summary>
    static bool DashContactPrevStep = true;
    static void SetVariant(string kv)
    {
        if (kv.StartsWith("DashContactPrevStep")) { DashContactPrevStep = !kv.EndsWith("=0"); return; }
        var p = kv.Split('='); bool v = p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase);
        var f = typeof(AshkaKit.Measured).GetField(p[0]); if (f != null) f.SetValue(null, v); else Out.WriteLine("unknown variant " + p[0]);
    }

    static KitEffect Marker(Live l) { return new KitEffect { Kind = (KitEffectKind)(-1), Cause = l.O != null ? l.O.Id : Id(l.E), Note = l.Type }; }

    static Vector2 CurrentPos(Char c, ReplayTick t) { var m = c.E.Movement; if (m != null && m.HasPosition) return m.Position; var fp = Vec(c.E, "Position"); return fp ?? c.Pos; }

    static void Seed(StateBag s, string name, EntityState e, RetailType type)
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
            if (c.HasPos) { c.PrevPos = c.Pos; c.HasPrev = true; }
            var m = e.Movement; if (m != null && m.HasPosition) { c.Pos = m.Position; c.HasPos = true; }
            else { var fp = Vec(e, "Position"); if (fp.HasValue) { c.Pos = fp.Value; c.HasPos = true; } }   // ArenaDummy: Position field, no movement component
            c.Health = F(e, "Health", c.Health); c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.Dead = F(e, "IsDead", 0) != 0 || F(e, "Health", 1) <= 0; c.UnHitable = F(e, "IsUnHitable", 0) != 0;
        }
    }

    // ------------------------------------------------------------ flights (Projectile component, replay seed)
    static void StartFlight(EntityState e, RetailType type, EntityId champ, int ms, Dictionary<EntityState, Live> live, KitScript s)
    {
        var st = Vec(e, "StartPosition"); var dir = Vec(e, "Direction"); double range = F(e, "Range", double.NaN);
        if (!st.HasValue || !dir.HasValue || double.IsNaN(range)) return;
        var def = ProjectileDef.For(type);
        var p = Projectile.FromSynced(def, Id(e), champ, (int)F(e, "Team", 0), st.Value, dir.Value, (float)range, ms);
        live[e] = new Live { E = e, Type = type.Name, P = p, Owner = champ };
    }
    static void ScoreFlight(Live l, RemovalRecord rem, ReplayTick t, Dictionary<EntityId, Char> chars)
    {
        var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target"); var tid = tf != null ? RefField(tf) : null;
        bool isChar = tid.HasValue && chars.ContainsKey(tid.Value);
        bool range = rem.Fields.Any(f => f.Hash == -1913042087);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : "other";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : pr.Kind == RemovalKind.RangeEnd);
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    static void ScoreContact(Live l, RemovalRecord rem, ReplayTick t, List<EntityState> spawned)
    {
        bool recordedHit = rem.Fields.Any(f => f.Hash == RemovalPayload.DashHit) || spawned.Any(e => e.TypeName == "MoltenFistLaunch" && Ref(e, "Target") == l.Owner);
        int ct = l.O.Get("contactTick", -1);
        Check(l.Type, "contact:hitOrMiss", recordedHit == (ct >= 0), "t" + t.Number + " recorded " + (recordedHit ? "hit" : "miss") + " predicted " + (ct >= 0 ? "hit@" + ct : "miss"));
        if (recordedHit) Check(l.Type, "contact:tick", ct == t.Number, "recorded t" + t.Number + " predicted t" + ct);
    }

    // ------------------------------------------------------------ comparison
    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> ashka, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityState, KitBuffView> buffEnt, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, AshkaData D)
    {
        // attribute each effect to the object type that emitted it
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }

        // damage / energy / shield per Ashka
        foreach (var a in ashka)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sh = F(c.E, "Shield", 0);
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Shield = sh; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, ds = sh - c.Shield;
            var mine = c.Pending.Concat(effects.Where(kv => kv.Value.Source == a)).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }   // entity not sent this tick: stats arrive with its next update
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.Dummy; };
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            foreach (var g in mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target)).GroupBy(kv => kv.Value.Target))
            {
                Char dc = chars[g.Key]; double drop = dc.Health - F(dc.E, "Health", dc.Health); double want = g.Sum(kv => kv.Value.Amount);
                var causes = g.Select(kv => kv.Key).Distinct().ToList();
                Check(causes.Count == 1 ? causes[0] : "(mixed)", "damage(dummy health)", Math.Abs(drop - want) < 0.01, "t" + t.Number + " dummy drop " + drop + " predicted " + want);
            }
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", MaxEnergy(cat, c.E.TypeId)); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
            {
                bool ok = Math.Abs(dd - pd) < 0.01;
                Check(dk, "damage", ok, "t" + t.Number + " dDamage " + dd.ToString("0.##") + " predicted " + pd.ToString("0.##") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            }
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe);
            }
            foreach (var kv in mine.Where(x => x.Value.Kind == KitEffectKind.Shield && x.Value.Target == a))
                Check(kv.Key, "shield", Math.Abs(ds - kv.Value.Amount) < 0.01 || Math.Abs(sh - kv.Value.Amount) < 0.01, "t" + t.Number + " dShield " + ds + " predicted +" + kv.Value.Amount);
            c.Damage = dmg; c.Energy = en; c.Shield = sh;
        }

        // buffs: predicted ApplyBuff / Knockback vs recorded owned buff spawns
        var used = new HashSet<EntityState>();
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Source) || !visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            if (m == null && ef.Kind == KitEffectKind.ApplyBuff && ef.TypeId == D.Ignite) m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.ApplyBuff && ef.Note == "Slow") Check(kv.Key, "slowFactor", Math.Abs(F(m, "SlowFactor", -1) - ef.Amount) < 0.006, "recorded " + F(m, "SlowFactor", -1));
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition");
                if (tp.HasValue)
                {
                    Char tk; var p0 = chars.TryGetValue(ef.Target, out tk) ? CurrentPos(tk, t) : ef.Position - ef.Direction * ef.Amount;
                    double err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount); Measure(kv.Key + " knockback TargetPosition error (m)", err);
                    Char tc; var view = ctx.Views.FirstOrDefault(v => v.Id == ef.Target);
                    if (chars.TryGetValue(ef.Target, out tc) && view.Id == ef.Target)
                    {
                        var cur = CurrentPos(tc, t); var off = ef.Position - view.Position;
                        Measure(kv.Key + " knockback TargetPosition error, P0 = target pre-move pose (m)", V2.Dist(tp.Value, ef.Position));
                        Measure(kv.Key + " knockback |TargetPosition - P0post| (m)", V2.Dist(tp.Value, cur));
                        Measure(kv.Key + " knockback angle push vs script dir (deg)", RetailGeometry.AngleDeg(tp.Value - cur, off));
                        Char oc2; if (chars.TryGetValue(ef.Source, out oc2)) Measure(kv.Key + " knockback angle push vs owner->target (deg)", RetailGeometry.AngleDeg(tp.Value - cur, cur - CurrentPos(oc2, t)));
                    }
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00"));
                }
            }
        }
        // recorded owned buff spawns nobody predicted (recall), for the buff types the kit scripts are responsible for
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e)) continue;
            var o = Ref(e, "Owner"); EntityId champ; if (o == null) continue;
            if (!ashka.Contains(o.Value) && !(owned.TryGetValue(o.Value, out champ))) continue;
            if (KitRegistry.Get(e.TypeId) is SearingFlightScript || KitRegistry.Get(e.TypeId) is MoltenFistScript || KitRegistry.Get(e.TypeId) is FireStormChannelScript || KitRegistry.Get(e.TypeId) is InfernalDisplacementScript) continue; // cast objects (Cast pipeline)
            if (e.TypeName == "MountBuff" || e.TypeName == "SpawnSummonBuff" || e.TypeName == "HideCharacterBuff" || e.TypeName == "RoundFinishedCC" || e.TypeName == "MoltenFistLaunch") continue;
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn);
        }
        foreach (var e in spawnedBuffs.Where(x => x.TypeId == D.Ignite && cat.TryGet(TypeRef(x, "AbilityType"), out wallAb) && wallAb.Name == "FireWallAbility"))
        {
            var tg = Ref(e, "Target"); Char tc; if (tg == null || !chars.TryGetValue(tg.Value, out tc)) continue;
            foreach (var w in WallLines)
            {
                var a = w.State.Vec("Position"); var mid = w.State.Vec("StartPosition"); var b = new Vector2(2 * mid.X - a.X, 2 * mid.Y - a.Y);
                var p = CurrentPos(tc, t); var q = GeometryMath.GetClosestPointOnLineSegment(a, b, p);
                Measure("FireWall Ignite: target distance to the line (m)", V2.Dist(p, q));
                Measure("FireWall Ignite: line age (s)", (t.Ms - w.SpawnMillis) / 1000.0);
                Measure("FireWall Ignite: target crossed the line this tick (1/0)", tc.HasPos && Crosses(tc.Pos, p, a, b) ? 1 : 0);
            }
        }
        // explained recall counts (predicted+matched)
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // spawns
        var usedS = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Spawn))
        {
            var ef = kv.Value; string sname = Name(cat, ef.TypeId);
            if (!visible(ef.Source)) { T.Add("(not visible to the recorder)|" + kv.Key + " spawn", true); continue; }
            var m = spawnedOwned.FirstOrDefault(e => !usedS.Contains(e) && e.TypeId == ef.TypeId);
            Check(kv.Key, "spawn:" + sname, m != null, "t" + t.Number + " predicted " + sname + " not spawned; owned spawns: " + string.Join(",", spawnedOwned.Select(e => e.TypeName)));
            if (m == null) continue;
            usedS.Add(m);
            var st = Vec(m, "StartPosition") ?? Vec(m, "Position");
            if (st.HasValue && ef.Position != default(Vector2))
            {
                double err = V2.Dist(st.Value, ef.Position); Measure(kv.Key + " -> " + sname + " start error (m)", err);
                Check(kv.Key, "spawnStart:" + sname, err <= 0.05, "t" + t.Number + " err " + err.ToString("0.000") + " recorded " + st + " predicted " + ef.Position);
            }
            if (ef.Amount > 0 && m.Has("Range")) Check(kv.Key, "spawnRange:" + sname, Math.Abs(F(m, "Range", -1) - ef.Amount) < 0.006, "recorded " + F(m, "Range", -1) + " predicted " + ef.Amount);
            if (sname == "MoltenFistLaunch")
            {
                Char oc; var tp = Vec(m, "TargetPosition");
                if (tp.HasValue && chars.TryGetValue(ef.Source, out oc))
                {
                    var p0 = CurrentPos(oc, t); var back = p0 - ef.Direction * ef.Amount; var fwd = p0 + ef.Direction * ef.Amount;
                    Measure("MoltenFistLaunch |TargetPosition - owner| (m)", V2.Dist(tp.Value, p0));
                    Measure("MoltenFistLaunch TargetPosition vs owner - dir*MaxRangeLaunch (m)", V2.Dist(tp.Value, back));
                    Measure("MoltenFistLaunch TargetPosition vs owner + dir*MaxRangeLaunch (m)", V2.Dist(tp.Value, fwd));
                }
            }
        }
        // recorded channel projectile / trail spawns nobody predicted
        foreach (var e in spawnedOwned)
        {
            if (usedS.Contains(e)) continue;
            if (e.TypeName == "FireStormProjectile" || e.TypeName == "InfernalDisplacementLineArea" || e.TypeName == "MoltenFistLaunch" || e.TypeName == "FireWallLine")
                Check("recall:" + e.TypeName, "spawnExplained", e.TypeName == "FireWallLine", "t" + t.Number + " unpredicted " + e.TypeName);
            else continue;
            if (e.TypeName == "FireWallLine") continue;
        }
        foreach (var e in usedS) T.Add("recall:" + e.TypeName + "|spawnExplained", true);

        // removals: RemoveSelf (scripted end) and RemoveBuff (consumed)
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveSelf))
        {
            bool rec = removedBy.Keys.Any(e => Id(e) == kv.Value.Target);
            Check(kv.Key, "removeSelf:" + kv.Value.Note, rec, "t" + t.Number + " predicted " + kv.Value.Note + " removal of " + kv.Value.Target + " not recorded this tick");
        }
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            bool rec = removedBy.Keys.Any(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec, "t" + t.Number);
        }
        // recorded removals of scripted objects with LastTick/TicksDone that the script did not predict this tick
        foreach (var kv in removedBy)
        {
            var e = kv.Key; var rem = kv.Value.Record;
            EntityId champ; if (!owned.TryGetValue(Id(e), out champ)) continue;
            var s = KitRegistry.Get(e.TypeId);
            bool scriptedEnd = s is IgniteScript || s is FireStormChannelScript || s is InfernalLineAreaScript;
            if (!scriptedEnd) continue;
            bool replaced = rem.Fields.Any(f => f.Hash == 236468642) || rem.Fields.Count > 2;
            if (replaced) continue;   // replaced by a newer instance / target died: BuffSystem, not the script
            bool predicted = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveSelf && x.Value.Target == Id(e));
            T.Add(e.TypeName + "|endTickRecall", predicted);
            if (!predicted) { List<string> l; if (!Fails.TryGetValue(e.TypeName + "|endTickRecall", out l)) Fails[e.TypeName + "|endTickRecall"] = l = new List<string>(); if (l.Count < 10) l.Add("t" + t.Number + " age " + (t.Ms - 0) + " payload " + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString()))); }
        }
        // empower consumption: every Blaze projectile spawn has a BlazeNewBuff removed this tick
        foreach (var e in spawnedOwned.Where(x => x.TypeName == "BlazeFireballProjectileHeavy"))
            Check("BlazeNewBuff", "consumedByBlazeCast", removedBy.Keys.Any(b => b.TypeId == D.BlazeNewBuff), "t" + t.Number);
    }

    static double MaxEnergy(RetailCatalog cat, int typeId) { RetailState st; return cat.Get(typeId).TryState("MaxEnergy", out st) ? st.DefaultFloat : 0; }
    static RetailType wallAb;
    internal static readonly List<KitObject> WallLines = new List<KitObject>();
    static bool Crosses(Vector2 p0, Vector2 p1, Vector2 a, Vector2 b)
    {
        Func<Vector2, Vector2, Vector2, float> cr = (o, u, v) => (u.X - o.X) * (v.Y - o.Y) - (u.Y - o.Y) * (v.X - o.X);
        float d1 = cr(a, b, p0), d2 = cr(a, b, p1), d3 = cr(p0, p1, a), d4 = cr(p0, p1, b);
        return d1 * d2 < 0 && d3 * d4 < 0;
    }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism (decision: script | promote | exception | generic | variant)
        new[]{"Fireball","Projectile","script","ReapplyBuff: Ignite refreshed on ignited targets; Magma bonus"},
        new[]{"FireballSecond","Projectile","script","inherits Fireball (SpawnOffset -0.1); same script"},
        new[]{"BlazeFireballProjectileHeavy","Projectile","script","consumes BlazeNewBuff on spawn; vocabulary hit (Ignite, knockback 0.7/0.1)"},
        new[]{"FireStormChannel","Effects","script","Ticks TickOnImpact fire FireStormProjectile; LastTick removal"},
        new[]{"FireStormWildfireChannel","Effects","script","variant (Wildfire rite): Duration 1.5, TickCount 4; same script"},
        new[]{"FireStormProjectile","Projectile","script","vocabulary hit (Ignite always, knockback 1/0.11), Magma bonus; Combustion unverified"},
        new[]{"SearingDisplacement","Movement","script","TravelBuff motion = Movement; landing Radius hit + FireWard/Blaze rite buffs"},
        new[]{"MoltenFist","Movement","script","Dash = Movement; contact: DashHit removal, MoltenFistLaunch rebound, Knockback 5/0.55, Slow 0.25/1.5, MoltenCore BlazeNewBuff"},
        new[]{"MoltenFistLaunch","Movement","generic","TravelBuff on the dasher spawned by the MoltenFist script; motion generic (movement gate 96%)"},
        new[]{"FireWall","Strikes","exception","StrikeRules LineFollowUp (registered by Strikes)"},
        new[]{"FireWallLine","Strikes","script","line contact applies Ignite with MinimumReapplyDuration gate (trigger rule unresolved)"},
        new[]{"Volcano","Strikes","script","throw landing: Radius hit Damage/Energy/Stun 0.6; Inferno/EmberFire hooks"},
        new[]{"VolcanoEruption","Strikes","script","variant (Eruption rite), Radius 2.1; same script"},
        new[]{"InfernalDisplacement","Movement","script","TravelBuff; trail AreaSpell at start; path hit once: Damage, FlyingStun, Ignite"},
        new[]{"InfernalDisplacementLineArea","Strikes","script","trail line Ticks: DamagePerTick + Ignite"},
        new[]{"Ignite","Effects","script","Ticks DoT (TickOnImpact), DestroyAfterTicks"},
        new[]{"FireWardBuff","Effects","script","Shield +FireWardShieldAmount on spawn"},
        new[]{"BlazeNewBuff","Effects","script","slot 1 -> BlazeFireballAbility; consumed by the Blaze cast"},
    };

    static readonly string[] Findings = {
        "Fireball ReapplyBuff: Ignite is re-applied only when the target already carries one (12/13 vs 12/41 when always applied).",
        "Ignite Ticks: TickOnImpact 0, D/3, 2D/3, D with the first tick on spawn+1 (mixed-cause damage ticks 3/3 vs 1/91 on the spawn tick); per-tick amount = Damage.",
        "WasReapplied (server-only Ignite state) gates Magma: MagmaNewUpgrade.BonusDamage (2) is added to the impact tick of an Ignite that did not replace a live one; reapplied impact ticks deal 2 (Ignite damage 252/254 with the rule, 195/254 without). Magma does not add to Fireball/Fire Storm hits (37/38 vs 36/38).",
        "Fire Storm channels: projectiles at TickOnImpact times k*D/(n-1), first on spawn+1, a tick fires when age + frame >= its time; start = owner pre-move pose + Direction*SpawnOffset.y (median 0.008 m), synced Range = Range - SpawnOffset.y; channel removed on the last tick (LastTick).",
        "Projectile knockbacks (Fire Storm 1 m/0.11 s, Blaze 0.7 m/0.1 s): P0 = target pose on the spawn tick (post-move, 0.23-0.31 m median error vs 0.32-0.38 pre-move); push along the flight Direction (9-12 deg median) beats hit-point->target (41-45 deg).",
        "Ashka's Damage/Energy stats arrive only on ticks her entity is sent; ArenaDummy hits credit Energy but not the Damage stat (dummy Health is scored instead). Energy saturates at MaxEnergy; about 20% of predicted EnergyGain ticks show no rise (Effects spec reports 92-98% coverage; cause unknown).",
        "Searing Flight landing: Radius 1.5 hit (Damage 10, EnergyGain 5) and Fire Ward (FireWardBuff + Shield 16 = FireWardShieldAmount) on the removal tick: 43/43 buffs, 44/44 shields.",
        "BlazeNewBuff (MoltenCore) is consumed on the Blaze cast tick (13/13); the Blaze projectile applies Ignite and Knockback 39 from data (7/7).",
        "Molten Fist: host dash contact tested along the previous tick's step (contact tick 21/27 vs 10/27 along this tick's step); 13/51 hit-or-miss disagreements remain (radius/Angle 90 cone not applied); knockback distance 4.5 m median vs KnockbackRange 5 (spread 3.1-6.3, movement spec 6.1); MoltenFistLaunch TargetPosition rule unknown (|TP-owner| median 2.7 m, MaxRangeLaunch 5).",
        "FireWallLine: the simple contact rule (touch + MinimumReapplyDuration) predicts 25 applications, 1 recorded. Recorded wall Ignites (26) hit targets 0.66 m median from the line (touching), line age median 0.51 s, never on a crossing; the trigger rule (TriggerTimer state, CustomCollisionCheck) is unresolved.",
        "InfernalDisplacement: path hit (Radius 1.2 swept along this tick's motion, once per target): FlyingStun 3/4, Ignite 3/4, Damage 4/4; trail area spawned at the start pose (0.01 m) and removed on its last tick 4/4; LineArea ticks every 0.5 s (TickOnImpact False) deal DamagePerTick 13/13 checks.",
        "Volcano/VolcanoEruption landing: Stun 26/26 (Duration = StunDuration), damage 26/26, energy 29/30.",
        "LevelBasedCooldown (FireStorm/MoltenFist/SearingDisplacement/Volcano abilities) is a per-level list [8,7,6]-style; Arena abilities run at Level 0 with the plain Cooldown constant (Cast gate passes these abilities without it). Not scripted.",
    };
    static readonly string[] LibraryRequests = {
        "Sim/MatchSim: call KitRegistry scripts (KitApi hooks OnSpawn/OnTick/OnHit/OnMoved/OnRemoved) and apply KitEffects with the existing libraries; AshkaKit.Install(catalog) registers Ashka.",
        "Sim/MatchSim: Ticks-driven objects (channels, Ignite) evaluate ticks from spawn+1 with the one-frame look-ahead (Effects BuffSystem.Step already looks ahead; it should skip the spawn tick for TickOnImpact buffs).",
        "Movement/Displacement: FindContact should be run at the start of a tick on the previous step (measured on MoltenFist); expose the object's Angle (cone) for dash contacts.",
        "Movement: knockback P0 = target pose on the spawn tick after its own motion; direction = source flight Direction for projectiles.",
        "Effects/BuffSystem: expose 'replaced a live instance' on Spawned events (Ignite WasReapplied) so kit scripts need not recompute it.",
        "Strikes/StrikeRules FireWall note: FireWallLine Ignite application rule is not a plain contact pulse (see findings).",
    };
    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        foreach (var row in KitTable)
        {
            var keys = T.C.Keys.Where(k => k.StartsWith(row[0] + "|", StringComparison.Ordinal)).ToList();
            int n = keys.Sum(k => T.C[k][0]), p = keys.Sum(k => T.C[k][1]);
            var checks = keys.ToDictionary(k => k.Substring(row[0].Length + 1), k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = n == 0 ? "no v410 checks" : 100.0 * p / n >= 95 ? (row[2] == "generic" ? "generic, gated" : row[2] == "exception" ? "exception, gated" : "scripted, gated") : (row[2] == "generic" ? "generic, partial" : "scripted, partial");
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p }, { "rate", Rate(p, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(30) + " " + row[2].PadRight(9) + " " + (Rate(p, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key + " " + kv.Value)));
        }
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = AshkaKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(AshkaKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        var report = new Dictionary<string, object> {
            { "scope", "Ashka kit scripts (dataserver/Kits/Ashka) replay-seeded against every v410 recording with an Igniter. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed." },
            { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "Rows '(not visible to the recorder)' are predictions whose owner or target was out of the recording client's sight (no spawn on the wire); '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes (energy pickups, round resets, unobserved projectiles). recall:* rows count recorded Ashka-owned spawns explained by a prediction on the same tick." } };
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"]);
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
