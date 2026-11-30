// RaigonGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...]
// Replay-seeded gate for the Raigon kit scripts (Kits/Raigon/RaigonKit.cs) on every v410 recording with a Swordmaster (only 261124-053721,
// 356 attributed releases). Same host model as the Ashka/Lucie gates: the gate mirrors the recorded world tick by tick, creates a KitObject for
// every Raigon-owned object a script drives (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved
// like MatchSim would, and compares the emitted KitEffects with what the original server did on the same tick:
//   melee    : Strikes Melee component hit list (owner post-move pose, AimDirectionOffset / AimDirection rule) vs recorded TargetsHit; the
//              recorded TargetsHit then drives OnHit (replay seed)
//   flight   : Projectile component (replay seed) removal tick/kind/target (SeismicShock; SlicingWinds projectiles piercing, PierceHits seeded
//              with the recorded initial Targets); recorded projectile hits / new Targets entries drive OnHit
//   contact  : DragonPalm / WrathOfTheTigerDash first contact (Displacement.FindContact on the previous step) drives OnHit
//   parry    : enemy melee TargetsHit / projectile hits on a parrying Raigon drive Parry.OnHit
//   damage   : predicted Damage by Raigon vs his Damage stat rise (dummy hits vs dummy Health)
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell are skipped; MaxEnergy cap)
//   heal     : predicted effective heals vs his Support stat rise
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, knockback TargetPosition) vs recorded Raigon-owned buff spawns (+ recall)
//   unbuff   : predicted RemoveBuff (Slicing Winds stance consumed) vs recorded removals
//   spawns   : predicted Spawn (CastProjectile, CounterAttack, PerilousHeightArea, AreaSlash, Duelist activation) vs recorded owned spawns this
//              tick or the next (+ recall)
//   rage     : kit Rage ledger vs the recorded Swordmaster Rage field on ticks where either changes
// Character poses: scripts see the previous tick's poses (pre-move); OnMoved/OnRemoved run after the tick's motion (post-move poses).
// Report: outputs/Data host - Raigon kit gate.json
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
using DataHost.Kits.Raigon;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class RaigonGate
{
    static TextWriter Out;
    static readonly string[] V410 = { "261124-053721", "261124-055058", "261124-060238", "261126-032744", "260623-093850" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;   // Damage / Support stats are synced at 0.1 precision
    const int WallHitField = -659385717, RangeEndField = -1913042087;
    static bool DashContactPrevStep = false, DashContactMapRadius = false, Debug = Environment.GetEnvironmentVariable("RAIGON_DEBUG") == "1";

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
    static List<EntityId> Ids(EntityState e, string f)
    {
        var l = new List<EntityId>(); var items = e.GetItems(f); if (items == null) return l;
        foreach (var it in items) { var m = IdRx.Match(it.ToString()); if (m.Success && m.Groups[1].Value != "0") l.Add(new EntityId(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))); }
        return l;
    }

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
        public Vector2 Pos, PrevPos; public bool HasPos, HasPrev;
        public double Health, MaxRecovery, Energy, Damage, Support; public bool HaveStats;
        public bool Dead, UnHitable, Dummy;
        public int RecRage = -1, LedgerRage = 0, RageRiseMs = 0;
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
        public Displacement Dash; public bool Hit; public HashSet<EntityId> SeenTargets;
    }
    sealed class PendingSpawn { public KitEffect E; public string Cause; public int Tick; }

    static readonly HashSet<string> CastObjects = new HashSet<string> { "HeavenlyStrike", "HeavenlyStrikeExtended", "Retribution", "RetributionChannel", "Parry", "DragonPalm", "DragonPalmRecast",
        "WrathOfTheTigerDash", "WrathOfTheTigerDashAimChannel", "WrathOfTheTigerDashOut", "AerialStrike", "RecastBuff", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC" };
    static readonly HashSet<string> ScriptSpawned = new HashSet<string> { "SlicingWindsProjectile", "SlicingWindsSecondProjectile", "ParryCounterattack", "PerilousHeightArea", "WrathOfTheTigerAreaSlash", "DuelistSlicingWindsActivate" };

    static int Run(string[] args, string root)
    {
        var replays = V410;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Raigon kit gate.json");

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        RaigonKit.Install(cat);
        var D = RaigonKit.Data;
        var raigonTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(@"Characters\Swordmaster", StringComparison.Ordinal)).Select(t => t.Id));
        var replayInfo = new List<object>();
        int releases = 0;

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
            var chars = new Dictionary<EntityId, Char>(); var raigon = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var pendingSpawns = new List<PendingSpawn>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            int ticks = 0, objects = 0, recReleases = 0;
            foreach (var t in w.Ticks())
            {
                ticks++;
                ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                foreach (var e in t.Spawned)
                    if (e.Has("Health") && e.Has("MaxHealth"))
                    {
                        RetailState rs; var ct = cat.Get(e.TypeId);
                        var c = new Char { E = e, Id = Id(e), Dummy = e.TypeName == "ArenaDummy", Radius = ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                        if (e.TypeName == "Swordmaster") raigon.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (raigon.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !raigon.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                foreach (var id in raigon)
                {
                    Char c; if (!chars.TryGetValue(id, out c)) continue;
                    var a = Vec(c.E, "AimDirection") ?? Vec(c.E, "AimDirectionOffset");
                    if (a.HasValue && V2.Len(a.Value) > 1e-3f) ctx.Aim[id] = V2.Norm(a.Value);
                }

                foreach (var e in t.Spawned)
                    if (e.TypeName == "MountBuff") { var tg = Ref(e, "Target"); if (tg.HasValue && raigon.Contains(tg.Value)) { var lg = D.Ledger(tg.Value); lg.Rage = 0; lg.WindCharges = 0; lg.WindBuff = 0; } }
                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner");
                    if (o == null) continue;
                    EntityId champ;
                    if (raigon.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (raigonTypes.Contains(e.TypeId) && TypeRef(e, "AbilityType") != 0 && !(cat.Get(e.TypeId).Is("Buff") && !CastObjects.Contains(e.TypeName))) recReleases++;
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                foreach (var e in t.Updated) { Live lu; if (live.TryGetValue(e, out lu) && lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e); }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // 1. OnTick for objects live before this tick
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                // 2. new objects: OnSpawn + OnTick (+ melee hit lists)
                var meleeHits = new List<KeyValuePair<Live, List<EntityId>>>();
                foreach (var e in spawnedOwned)
                {
                    var type = cat.Get(e.TypeId); var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (ProjectileDef.IsProjectileFamily(type) && raigonTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live);
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++;
                    Char oc; chars.TryGetValue(champ, out oc);
                    if (s is DragonPalmScript || s is WrathDashScript)
                    {
                        var tp = Vec(e, "TargetPosition");
                        if (oc != null && tp.HasValue)
                        { l.Dash = Displacement.FromState(DisplacementDef.For(type), t.Ms, oc.HasPos ? oc.Pos : oc.PrevPos, tp.Value, (float)F(e, "Duration", type.Single("Duration"))); l.Dash.Team = ko.Team; l.Dash.Target = champ; ko.State["Direction"] = l.Dash.Direction; }
                    }
                    if (Debug && type.Name == "PerilousHeightArea")
                        foreach (var c in ctx.Views) foreach (var bv in ctx.BuffsOn(c.Id)) Out.WriteLine("DBG t" + t.Number + " ms" + t.Ms + " " + c.Id + " " + Name(cat, bv.TypeId) + " create " + bv.CreateMillis + " dur " + bv.Duration + " owner " + bv.Owner);
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                    if (MeleeDef.IsMelee(type))
                    {
                        var recorded = Ids(e, "TargetsHit");
                        if (oc != null)
                        {
                            var def = MeleeDef.For(type);
                            var dir = def.AimField == "AimDirection" ? (Vec(oc.E, "AimDirection") ?? Vec(oc.E, "AimDirectionOffset")) : (Vec(oc.E, "AimDirectionOffset") ?? Vec(oc.E, "AimDirection"));
                            if (dir.HasValue)
                            {
                                var m = Melee.Spawn(def, ko.Id, champ, ko.Team, CurrentPos(oc), dir.Value, ctx);
                                bool allChars = recorded.All(x => chars.ContainsKey(x));
                                Check(type.Name, allChars ? "melee:hits" : "melee:hits(non-char consistent)", allChars ? new HashSet<EntityId>(m.TargetsHit).SetEquals(recorded) : m.TargetsHit.All(recorded.Contains),
                                    "t" + t.Number + " predicted [" + string.Join(",", m.TargetsHit) + "] recorded [" + string.Join(",", recorded) + "] candidates [" + string.Join(",", m.Candidates) + "]");
                            }
                        }
                        meleeHits.Add(new KeyValuePair<Live, List<EntityId>>(l, recorded));
                    }
                }
                // 3. contacts: melee (recorded TargetsHit), projectile flights (component), recorded projectile hits / pierces, dash contacts, parry triggers
                foreach (var kv in meleeHits)
                    foreach (var tid in kv.Value)
                    {
                        var view = ctx.Views.FirstOrDefault(v => v.Id == tid);
                        if (view.Id == tid) { ctx.Effects.Add(Marker(kv.Key)); kv.Key.S.OnHit(ctx, kv.Key.O, view, view.Position); }
                    }
                foreach (var l in live.Values.ToList())
                {
                    if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                    if (l.Dash != null && l.O != null && !l.Hit && t.Ms > l.O.SpawnMillis && (t.Ms - l.O.SpawnMillis) / 1000f <= l.O.State.Float("Duration", l.O.Type.Single("Duration")) + DashContactSlack)
                    {
                        Char oc; if (!chars.TryGetValue(l.Owner, out oc) || !oc.HasPos) continue;
                        int ci = DashContactPrevStep ? (oc.HasPrev ? Contact(l, oc.PrevPos, oc.Pos, ctx.Views) : -1) : Contact(l, oc.Pos, CurrentPos(oc), ctx.Views);
                        if (Debug && l.Type == "DragonPalm") foreach (var v in ctx.Views) if (v.Team != l.O.Team) Out.WriteLine("DBGP t" + t.Number + " age " + (t.Ms - l.O.SpawnMillis) + " " + v.Id + " segDist " + SegDist(oc.PrevPos, oc.Pos, v.Position).ToString("0.00") + "/" + SegDist(oc.Pos, CurrentPos(oc), v.Position).ToString("0.00") + " r " + v.SpellCollisionRadius + " unhit " + v.IsUnHitable + (ci >= 0 && ctx.Views[ci].Id == v.Id ? " CONTACT" : ""));
                        if (ci >= 0) { l.Hit = true; ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, ctx.Views[ci], ctx.Views[ci].Position); l.O.Scratch["contactTick"] = t.Number; }
                    }
                    // piercing projectile: new entries of the synced Targets list drive OnHit
                    if (l.O != null && l.SeenTargets != null)
                    {
                        RemovedEntity re; var src = removedBy.TryGetValue(l.E, out re) ? re.Final : l.E;
                        foreach (var tid in Ids(src, "Targets"))
                        {
                            if (!l.SeenTargets.Add(tid)) continue;
                            var view = ctx.Views.FirstOrDefault(v => v.Id == tid);
                            if (view.Id == tid) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P != null ? l.P.Position : view.Position); }
                        }
                    }
                }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    if (l.P != null) ScoreFlight(l, rem, t, chars);
                    if (l.O == null || l.SeenTargets != null) continue;
                    var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target");
                    if (tf != null && l.P != null)
                    {
                        var tid = RefField(tf); var view = ctx.Views.FirstOrDefault(v => tid.HasValue && v.Id == tid.Value);
                        if (tid.HasValue && view.Id == tid.Value) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                    }
                }
                // parry triggers: enemy direct hits on a parrying Raigon this tick
                foreach (var l in live.Values.Where(x => x.O != null && x.S is ParryScript).ToList())
                {
                    var me = l.O.Target.Index != 0 ? l.O.Target : l.Owner;
                    var attackers = new List<EntityId>();
                    foreach (var e in t.Spawned)
                    {
                        if (owned.ContainsKey(Id(e)) || (int)F(e, "Team", l.O.Team) == l.O.Team || !MeleeDef.IsMelee(cat.Get(e.TypeId))) continue;
                        if (Ids(e, "TargetsHit").Contains(me)) { var o = Ref(e, "Owner"); if (o.HasValue) attackers.Add(o.Value); }
                    }
                    foreach (var kv in removedBy)
                    {
                        if (owned.ContainsKey(Id(kv.Key)) || (int)F(kv.Key, "Team", l.O.Team) == l.O.Team || !ProjectileDef.IsProjectileFamily(cat.Get(kv.Key.TypeId))) continue;
                        var tf = kv.Value.Record.Fields.FirstOrDefault(f => f.Name == "Target"); var tid = tf != null ? RefField(tf) : null;
                        if (tid.HasValue && tid.Value == me) { var o = Ref(kv.Key, "Owner"); if (o.HasValue) attackers.Add(o.Value); }
                    }
                    foreach (var a in attackers)
                    {
                        var view = ctx.Views.FirstOrDefault(v => v.Id == a); if (view.Id != a) view = new CharacterView { Id = a, Team = l.O.Team == 1 ? 2 : 1 };
                        ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
                    }
                }
                // 4. post-move: OnMoved, then removals
                ctx.PostMove = true;
                if (Debug) foreach (var l in live.Values.Where(x => x.O != null && x.S is HeavenlyStrikeScript && !x.O.Get("landed", false)))
                {
                    float age = (t.Ms - l.O.SpawnMillis) / 1000f; if (age < 0.5f) continue;
                    Vector2 land; ctx.TryPosition(l.Owner, out land); var dir = V2.Norm(l.O.State.Vec("Direction")); var tpos = l.O.State.Vec("TargetPosition");
                    foreach (var v in ctx.Views) if (v.Team != l.O.Team) { Vector2 p; ctx.TryPosition(v.Id, out p); var rel = p - land; float along = V2.Dot(rel, dir), perp = Math.Abs(rel.X * dir.Y - rel.Y * dir.X); if (V2.Dist(p, land) < 5) Out.WriteLine("DBGH t" + t.Number + " age " + age.ToString("0.000") + " " + v.Id + " along " + along.ToString("0.00") + " perp " + perp.ToString("0.00") + " land-tp " + V2.Dist(land, tpos).ToString("0.00") + " pre " + V2.Dist(v.Position, land).ToString("0.00") + " unhit " + v.IsUnHitable); }
                }
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    if (l.O != null)
                    {
                        var rem = kv.Value.Record;
                        string why = rem.Fields.Any(f => f.Hash == WallHitField) ? "WallHit" : rem.Fields.Any(f => f.Name == "Interrupted") ? "Interrupted" : rem.Fields.Any(f => f.Name == "LastTick") ? "LastTick"
                            : rem.Fields.Any(f => f.Name == "Duration") ? "Duration" : rem.Fields.Count == 0 ? "Expired" : "Other";
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                        if (l.S is HeavenlyStrikeScript) Measure("HeavenlyStrike: removal age (s)", (t.Ms - l.O.SpawnMillis) / 1000.0);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, raigon, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live, pendingSpawns);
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
                    if (ty.Is(D.HawkBuff)) WeakenOf[bv.Id] = (float)F(e, "WeakenFactor", WeakenDefault(cat, e));
                    buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                }
                Advance(chars, t);
            }
            Out.WriteLine(rn + ": Swordmaster " + string.Join(",", raigon) + " ticks " + ticks + " scripted objects " + objects + " kit releases " + recReleases);
            releases += recReleases;
            if (raigon.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "swordmasters", raigon.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects }, { "kitReleases", recReleases },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat, releases);
        return 0;
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        if (p[0] == "DashContactMapRadius") { DashContactMapRadius = p.Length < 2 || p[1] == "1" || p[1] == "true"; return; }
        if (p[0] == "DashContactSlack") { DashContactSlack = float.Parse(p[1], Inv); return; }
        if (p[0] == "DashRadiusScale") { DashRadiusScale = float.Parse(p[1], Inv); return; }
        if (p[0] == "DashContactPrevStep") { DashContactPrevStep = p.Length < 2 || p[1] == "1" || p[1] == "true"; return; }
        var f = typeof(RaigonKit.Measured).GetField(p[0]); if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Dash body contact (host side; measured on DragonPalm 11/11 recorded contacts, 1 false positive): during the dash Duration, this tick's
    /// step a->b within Radius (else FakeRadius 1.2) + the dash's MapCollisionRadius (0.4) of a target centre (DashContactMapRadius; the
    /// FindContact form Radius + SpellCollisionRadius is too wide: 1.8 m catches a non-contact at 1.80 m and fires one tick early).</summary>
    static float DashRadiusScale = 0.8f, DashContactSlack = 0f;
    static int Contact(Live l, Vector2 a, Vector2 b, IReadOnlyList<CharacterView> chars)
    {
        float r = l.O.Type.Single("Radius", 0); if (r <= 0) r = l.O.Type.Single("FakeRadius", 0); r *= DashRadiusScale;
        int best = -1; float bestT = float.MaxValue;
        var ab = b - a; float L2 = V2.Dot(ab, ab);
        for (int i = 0; i < chars.Count; i++)
        {
            var c = chars[i];
            if (c.Id == l.Owner || c.IsDead || c.IsUnHitable || c.Team == l.O.Team) continue;
            float tt = L2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(c.Position - a, ab) / L2)) : 0;
            float R = DashContactMapRadius ? r + l.O.State.Float("MapCollisionRadius", l.O.Type.Single("MapCollisionRadius", 0.4f)) : r + c.SpellCollisionRadius;
            if (V2.Dist(a + ab * tt, c.Position) <= R && tt < bestT) { bestT = tt; best = i; }
        }
        return best;
    }

    static float SegDist(Vector2 a, Vector2 b, Vector2 c) { var ab = b - a; float L2 = V2.Dot(ab, ab); float tt = L2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(c - a, ab) / L2)) : 0; return V2.Dist(a + ab * tt, c); }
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
            if (c.HasPos) { c.PrevPos = c.Pos; c.HasPrev = true; }
            var m = e.Movement; if (m != null && m.HasPosition) { c.Pos = m.Position; c.HasPos = true; }
            else { var fp = Vec(e, "Position"); if (fp.HasValue) { c.Pos = fp.Value; c.HasPos = true; } }
            c.Health = F(e, "Health", c.Health); c.MaxRecovery = F(e, "MaxRecoveryHealth", F(e, "MaxHealth", c.MaxRecovery));
            c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.Dead = F(e, "IsDead", 0) != 0 || F(e, "Health", 1) <= 0; c.UnHitable = F(e, "IsUnHitable", 0) != 0;
        }
    }

    // ------------------------------------------------------------ flights (Projectile component, replay seed)
    static void StartFlight(EntityState e, RetailType type, EntityId champ, int ms, Dictionary<EntityState, Live> live)
    {
        var st = Vec(e, "StartPosition"); var dir = Vec(e, "Direction"); double range = F(e, "Range", double.NaN);
        if (!st.HasValue || !dir.HasValue || double.IsNaN(range)) return;
        var p = Projectile.FromSynced(ProjectileDef.For(type), Id(e), champ, (int)F(e, "Team", 0), st.Value, dir.Value, (float)range, ms);
        var l = new Live { E = e, Type = type.Name, P = p, Owner = champ };
        if (p.Def.Piercing) { var seed = Ids(e, "Targets"); p.PierceHits.AddRange(seed); l.SeenTargets = new HashSet<EntityId>(seed); }
        live[e] = l;
    }
    static void ScoreFlight(Live l, RemovalRecord rem, ReplayTick t, Dictionary<EntityId, Char> chars)
    {
        var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target"); var tid = tf != null ? RefField(tf) : null;
        bool isChar = tid.HasValue && chars.ContainsKey(tid.Value);
        bool range = rem.Fields.Any(f => f.Hash == RangeEndField);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : "other";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr + " payload " + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString()))); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : (pr.Kind == RemovalKind.RangeEnd || pr.Kind == RemovalKind.Pierce));
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
        if (l.SeenTargets != null)
        {
            var finalTargets = new HashSet<EntityId>(l.SeenTargets.Where(chars.ContainsKey));
            var pred = new HashSet<EntityId>(l.P.PierceHits.Where(chars.ContainsKey));
            Check(l.Type, "flight:pierceTargets", pred.SetEquals(finalTargets), "t" + t.Number + " predicted [" + string.Join(",", pred) + "] recorded [" + string.Join(",", finalTargets) + "]");
        }
    }

    // ------------------------------------------------------------ comparison
    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> raigon, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, RaigonData D, Dictionary<EntityState, Live> live, List<PendingSpawn> pendingSpawns)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.Dummy; };

        // effective heal per recipient this tick: min(sum, MaxRecoveryHealth - Health) on the previous tick's values
        var healEff = new Dictionary<int, double>();
        foreach (var g in effects.Select((kv, i) => new { kv, i }).Where(x => x.kv.Value.Kind == KitEffectKind.Heal).GroupBy(x => x.kv.Value.Target))
        {
            Char tc; double room = chars.TryGetValue(g.Key, out tc) ? Math.Max(0, tc.MaxRecovery - tc.Health) : 1e9;
            // healing received on a Weakened recipient is cut by the buff's WeakenFactor (Effects fold; Sirius CrescentStrikeCharged 0.5)
            double cut = 1; foreach (var b in ctx.BuffsOn(g.Key)) { float wf; if (WeakenOf.TryGetValue(b.Id, out wf)) cut *= 1 - wf; }
            foreach (var x in g) { double eff = Math.Min(room, x.kv.Value.Amount * cut); room -= eff; healEff[x.i] = eff; }
        }
        var effList = effects.Select((kv, i) => new { kv, i }).ToList();

        foreach (var a in raigon)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sup = F(c.E, "Support", 0);
            var mineNow = effList.Where(x => x.kv.Value.Source == a).Select(x => { var ef = x.kv.Value; if (ef.Kind == KitEffectKind.Heal) ef.Amount = (float)healEff[x.i]; return new KeyValuePair<string, KitEffect>(x.kv.Key, ef); }).ToList();
            // rage: kit ledger vs recorded Rage
            int rec = (int)F(c.E, "Rage", -1), led = D.RageOf(a);
            bool sent = t.Updated.Contains(c.E) || t.Spawned.Contains(c.E);
            if (sent && rec >= 0 && (rec != c.RecRage || led != c.LedgerRage) && c.RecRage >= 0)
            {
                var rc = effects.Where(x => x.Value.Source == a).Select(x => x.Key).Distinct().ToList();
                Check("Rage(ledger)", "rage", rec == led, "t" + t.Number + " recorded " + c.RecRage + "->" + rec + " ledger " + c.LedgerRage + "->" + led + " causes [" + string.Join(",", rc) + "] ms since last recorded rise " + (t.Ms - c.RageRiseMs));
                if (rec < c.RecRage && rc.Count == 0) Measure("Rage: recorded drop with no kit cause, ms since the last rise", t.Ms - c.RageRiseMs);
            }
            if (sent && rec > c.RecRage && c.RecRage >= 0) c.RageRiseMs = t.Ms;
            if (sent && rec >= 0) c.RecRage = rec;
            c.LedgerRage = led;
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Support = sup; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, dsu = sup - c.Support;
            var mine = c.Pending.Concat(mineNow).ToList();
            if (!sent) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            foreach (var g in mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target)).GroupBy(kv => kv.Value.Target))
            {
                Char dc = chars[g.Key]; double drop = dc.Health - F(dc.E, "Health", dc.Health); double want = g.Sum(kv => kv.Value.Amount);
                var causes = g.Select(kv => kv.Key).Distinct().ToList();
                Check(causes.Count == 1 ? causes[0] : "(mixed)", "damage(dummy health)", Math.Abs(drop - want) < 0.01, "t" + t.Number + " dummy drop " + drop + " predicted " + want);
            }
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + "->" + kv.Value.Target + ":" + kv.Value.Amount.ToString("0.###") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe);
            }
            if (mine.Any(kv => kv.Value.Kind == KitEffectKind.Heal))
            {
                double ph = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Sum(kv => kv.Value.Amount);
                var hc = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Key).Distinct().ToList();
                string hk = hc.Count == 1 ? hc[0] : "(mixed)";
                Check(hk, "heal(support)", Math.Abs(dsu - ph) < Quant, "t" + t.Number + " dSupport " + dsu.ToString("0.###") + " predicted " + ph.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Key + "->" + kv.Value.Target + ":" + kv.Value.Amount.ToString("0.###") + "(" + kv.Value.Note + ")")) + "]");
            }
            else if (dsu > 0.001) Check("(none predicted)", "heal(support)", false, "t" + t.Number + " dSupport " + dsu.ToString("0.###"));
            c.Damage = dmg; c.Energy = en; c.Support = sup;
        }

        // buffs: predicted ApplyBuff / Knockback vs recorded owned buff spawns
        var used = new HashSet<EntityState>();
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Source) || !visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + "(" + CharType(chars, ef.Target) + ")" + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition");
                if (tp.HasValue)
                {
                    Char tk; var p0 = chars.TryGetValue(ef.Target, out tk) ? CurrentPos(tk) : ef.Position - ef.Direction * ef.Amount;
                    var want = p0 + ef.Direction * ef.Amount;
                    var src = cat.Find(kv.Key); RetailType bt;
                    var spec = src != null && src.TypeId("BuffType") != 0 && cat.TryGet(src.TypeId("BuffType"), out bt) && bt.Single("KnockbackRange") > 0 ? (KnockbackRules.For(bt) ?? KnockbackRules.For(src)) : KnockbackRules.For(src);
                    if (src != null && ctx.HasRite(ef.Source, RaigonKit.Data.PerilousHeightRite) && src.Name == "SeismicShock") { RetailType pt; if (cat.TryGet(RaigonKit.Data.PerilousBuff, out pt)) spec = KnockbackRules.For(pt) ?? spec; }
                    if (spec != null && tk != null)
                    {
                        var hit = new KnockbackHit { TargetPos = p0, OwnerPos = p0 - ef.Direction, SourceCenter = p0 - ef.Direction, SourceDirection = ef.Direction, OwnerAim = ef.Direction,
                            InputDirection = Vec(tk.E, "InputDirection") ?? default(Vector2), MovementSpeed = (float)F(tk.E, "MovementSpeed", 0) };
                        Vector2 kdir; float kdur; KnockbackRules.Plan(spec, hit, out want, out kdur, out kdir);
                    }
                    // the kit's part is direction + range from P0; input influence is Movement's (KnockbackRules.Plan, distribution only)
                    double err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount);
                    Measure(kv.Key + " knockback TargetPosition error with KnockbackRules.Plan input influence (m)", V2.Dist(tp.Value, want));
                    Measure(kv.Key + " knockback TargetPosition error without input influence (m)", err);
                    Measure(kv.Key + " knockback |TargetPosition - P0| (m)", V2.Dist(tp.Value, p0));
                    Measure(kv.Key + " knockback angle push vs script dir (deg)", RetailGeometry.AngleDeg(tp.Value - p0, ef.Direction));
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00"));
                }
            }
        }
        // recall: recorded Raigon-owned buff spawns nobody predicted (cast objects / script spawns excluded)
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e)) continue;
            var ty = cat.Get(e.TypeId); if (ty == null || !ty.Is("Buff")) continue;
            if (CastObjects.Contains(e.TypeName) || ScriptSpawned.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn);
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // unbuff: predicted RemoveBuff vs recorded removals (same type + target) this tick
        var usedR = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            var m = removedBy.Keys.FirstOrDefault(e => !usedR.Contains(e) && e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "removeBuff:" + Name(cat, kv.Value.TypeId), m != null, "t" + t.Number + " predicted removal of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
            if (m != null) usedR.Add(m);
        }
        foreach (var kv in removedBy.Where(x => (x.Key.TypeId == D.WindBuff1 || x.Key.TypeId == D.WindBuff2) && raigon.Contains(Ref(x.Key, "Target") ?? default(EntityId))))
        {
            bool roundEnd = kv.Value.Record.Fields.Count > 0;
            if (roundEnd) { T.Add("SlicingWindsBuff (end kind)|round end / dispel payload", true); continue; }
            Check("recall:removeBuff", kv.Key.TypeName, usedR.Contains(kv.Key), "t" + t.Number + " recorded removal of " + kv.Key.TypeName + " not predicted");
        }

        // spawns: predicted Spawn vs recorded owned spawns this tick or the next
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Spawn)) pendingSpawns.Add(new PendingSpawn { E = kv.Value, Cause = kv.Key, Tick = t.Number });
        var usedS = new HashSet<EntityState>();
        foreach (var ps in pendingSpawns.ToList())
        {
            var m = spawnedOwned.FirstOrDefault(e => !usedS.Contains(e) && e.TypeId == ps.E.TypeId && owned[Id(e)] == ps.E.Source);
            if (m != null)
            {
                usedS.Add(m); pendingSpawns.Remove(ps);
                Check(ps.Cause, "spawn:" + Name(cat, ps.E.TypeId), true);
                Measure("spawn delay ticks: " + Name(cat, ps.E.TypeId), t.Number - ps.Tick);
                var sp = Vec(m, "Position") ?? Vec(m, "StartPosition");
                if (sp.HasValue && V2.Len(ps.E.Position) > 0) Measure("spawn position error (m): " + Name(cat, ps.E.TypeId), V2.Dist(sp.Value, ps.E.Position));
                var sd = Vec(m, "Direction");
                if (sd.HasValue && V2.Len(ps.E.Direction) > 0) Measure("spawn direction error (deg): " + Name(cat, ps.E.TypeId), RetailGeometry.AngleDeg(sd.Value, ps.E.Direction));
            }
            else if (t.Number - ps.Tick >= 1)
            {
                pendingSpawns.Remove(ps);
                Check(ps.Cause, "spawn:" + Name(cat, ps.E.TypeId), false, "t" + ps.Tick + " predicted spawn of " + Name(cat, ps.E.TypeId) + (ps.E.Note != null ? " (" + ps.E.Note + ")" : "") + " not recorded by t" + t.Number);
            }
        }
        foreach (var e in spawnedOwned)
        {
            if (!ScriptSpawned.Contains(e.TypeName)) continue;
            if (usedS.Contains(e)) { T.Add("recall:spawn|" + e.TypeName, true); continue; }
            bool later = pendingSpawns.Count == 0 && false;
            Check("recall:spawn", e.TypeName, later, "t" + t.Number + " recorded " + e.TypeName + " not predicted");
        }
    }

    static readonly Dictionary<EntityId, float> WeakenOf = new Dictionary<EntityId, float>();
    /// <summary>WeakenFactor of a Weaken buff spawn when the field is not on the wire: the applying ability's cast object WeakenFactor, else 0.5.</summary>
    static float WeakenDefault(RetailCatalog cat, EntityState e)
    {
        RetailType ab; int a = TypeRef(e, "AbilityType");
        if (a != 0 && cat.TryGet(a, out ab)) { RetailType co; int c = ab.TypeId("CastObject"); if (c != 0 && cat.TryGet(c, out co) && co.Single("WeakenFactor") > 0) return co.Single("WeakenFactor"); }
        return 0.5f;
    }
    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism (decision: script | exception | promote | generic)
        new[]{"SwordSlash","Strikes","script","Melee hit list generic (Strikes 330/330); hit: Damage 10 + EnergyGain 6, Rage +1 (MaxRage 3), Retribution cooldown -1 s"},
        new[]{"SwordSlashSecond","Strikes","script","chain link (Cast AbilityNext); same hit residue as SwordSlash (BuffWasDestroyed = presentation)"},
        new[]{"SlicingWinds","Strikes","script","empowered primary: stance buff swap + charges-1, CastProjectile next tick; hit Damage 10 + Energy 6 + owner heal 12 + Rage"},
        new[]{"SlicingWindsSecond","Strikes","script","second stance link (same script; no v410 release)"},
        new[]{"SlicingWindsProjectile","Projectile","script","piercing projectile (component, PierceHits seeded with the melee target); per target k: 10*0.65^k damage, owner heal 14*0.65^k"},
        new[]{"SlicingWindsSecondProjectile","Projectile","script","same script (no v410 evidence)"},
        new[]{"SlicingWindsBuff","Effects","script","stance buff; charges in the kit ledger (MaxCharges 3): appears on 0->n (OverflowingPower per champion hit, EX activation, Duelist)"},
        new[]{"SlicingWindsBuffSecond","Effects","script","second stance buff: added by SlicingWinds when charges remain, removed by SlicingWindsSecond"},
        new[]{"SlicingWindsActivate","(none)","script","EX activation BaseObject: +Charges 2 (no v410 activation)"},
        new[]{"DuelistSlicingWindsActivate","(none)","script","Duelist activation BaseObject: +Charges 1 (rite not equipped in v410)"},
        new[]{"HeavenlyStrike","Movement","script","TravelBuff motion = Movement; landing at Duration: capsule Range 2.25 x Radius 0.5 + body ahead of the landing pose; Damage 20 (+8 RoyalDescent) + slow 1.2, EnergyGain 7, OverflowingPower charges per champion hit"},
        new[]{"HeavenlyStrikeExtended","Movement","script","Acrobatics/TigerAndDragon variant (MaxRange 7.475); same script (no v410 evidence)"},
        new[]{"Retribution","Movement","exception","Dash with DisplacementRules 'Retribution' (stop on contact/terrain, removal at Duration); SpellType RetributionChannel = host chain"},
        new[]{"RetributionChannel","Effects","script","strike at ImpactDelay: cone 2.4/120 nearest first; (11+3*Rage)*0.65^k damage, (7+2*Rage)*0.65^k owner heal, EnergyGain 7, push 0.5/0.15, BindingLight slow 0.5+0.3*Rage; Rage spent"},
        new[]{"Parry","Effects","script","Trance (Duration 1.5, slow = Effects); incoming direct hit: ParryCounterattack (lockout ParryAnimationTime), Riposte/Duelist hooks; end: Invigorate heal 8 within 2.5"},
        new[]{"ParryCounterattack","Strikes","script","Melee with the AimDirection exception (StrikeRules); hit: Damage 14 + Stun 0.5"},
        new[]{"Riposte","Effects","script","Riposte spin Ticks 2: Damage/2 + Stun 0.3 within 2.25 (no v410 evidence)"},
        new[]{"SeismicShock","Projectile","script","generic flight; hit: Damage 10 + EnergyGain 7, knock-up debuff (PerilousHeight variant) 1.4 s + Knockback 2/1.6 along Direction"},
        new[]{"TectonicShock","Projectile","script","EX variant (Tectonic debuff); same script (no v410 evidence)"},
        new[]{"SeismicShockDebuff","Effects","script","knock-up debuff (Effects timing); no residue without PerilousHeight"},
        new[]{"SeismicShockDebuffPerilousHeight","Effects","script","expiry spawns PerilousHeightArea at the target"},
        new[]{"TectonicShockDebuff","Effects","script","Incapacitate knock-up (Effects); no v410 evidence"},
        new[]{"TectonicShockDebuffPerilousHeight","Effects","script","expiry spawns PerilousHeightArea (no v410 evidence)"},
        new[]{"PerilousHeightArea","(none)","script","BaseObject: landed (unhittable) target TargetDamage 10, other enemies in Radius 2 AreaDamage 16 + FadingSnare 1.2"},
        new[]{"DragonPalm","Movement","script","Dash (Movement ForcedStop rule); contact (0.8*FakeRadius + body, this step): Damage 10, DragonPalmKnockbackWall 5/0.3 along the dash, FadingSnare 1.0"},
        new[]{"DragonPalmRecast","Movement","script","DragonMastery recast; same script (no v410 evidence)"},
        new[]{"DragonPalmKnockbackWall","Effects","script","knockback (Movement); wall-collision removal (payload -659385717): Damage 10"},
        new[]{"AerialStrike","Movement","script","TravelBuff to a knocked-up enemy; Damage 6 + AerialSlashDebuff + knockback (no v410 evidence)"},
        new[]{"AerialStrikeDebuff","Effects","script","knock-up debuff (Effects); registered with the AerialStrike script (no v410 evidence)"},
        new[]{"WrathOfTheTigerDash","Movement","script","Dash; contact: Damage 20 + spawns WrathOfTheTigerAreaSlash"},
        new[]{"WrathOfTheTigerAreaSlash","Effects","script","Ticks (k+1)*3/15: next enemy in Radius 5 (least recent first) gets WrathOfTheTigerTargetDebuff"},
        new[]{"WrathOfTheTigerTargetDebuff","Effects","script","spawn: Damage 6"},
        new[]{"WrathOfTheTigerDashAimChannel","Effects","promote","channel; EndSpell = host chain; no residue (effects gate 15/15)"},
        new[]{"WrathOfTheTigerDashOut","Movement","promote","dash out; no residue (movement 1/1)"},
        new[]{"WrathOfTheTigerRecast","(none)","promote","recast object: DestroyObjectType removes the AreaSlash (generic removal)"},
        new[]{"Rage(ledger)","Rites","script","Swordmaster Rage component: +Rage per primary hit (cap 3), read by RetributionChannel, cleared at the channel end"},
    };

    static readonly string[][] OtherObjects = {
        new[]{"SwordSlashAbility / SwordSlashSecondAbility","Cast","generic (Cast open item)","cast gate 5/110, 7/84 (release clock of chained primaries, Cast stream)"},
        new[]{"SlicingWindsAbility / SlicingWindsSecondAbility","Cast","generic (Cast open item)","cast gate 0/14: PrimaryAttack override by the stance buff (Cast stream)"},
        new[]{"HeavenlyStrikeAbility","Cast","generic, gated","cast gate 33/36"},
        new[]{"RetributionAbility","Cast","generic, gated","cast gate 26/31"},
        new[]{"ParryAbility","Cast","generic, gated","cast gate 24/28"},
        new[]{"SeismicShockAbility","Cast","generic, gated","cast gate 24/34"},
        new[]{"DragonPalmAbility","Cast","generic, gated","cast gate 14/18"},
        new[]{"WrathOfTheTigerAbility","Cast","generic, gated","cast gate 1/1"},
        new[]{"SlicingWindsActivateAbility, RiposteAbility, AerialStrikeAbility, TectonicShockAbility, DragonPalmRecastAbility, HeavenlyStrikeExtendedAbility, WrathOfTheTigerRecastAbility","Cast","generic, no evidence",""},
        new[]{"OverflowingPowerUpgrade","Rites","script, gated (indirect)","HeavenlyStrikeScript grants OverflowingPowerCharges per champion hit (SlicingWindsBuff spawns/removals)"},
        new[]{"RoyalDescentUpgrade","Rites","script, gated (indirect)","HeavenlyStrikeScript +8 damage and GradualSlow 1.2 on landing hits"},
        new[]{"BindingLightUpgrade","Rites","script, gated (indirect)","RetributionChannelScript GradualSlow 0.5 + 0.3*Rage"},
        new[]{"InvigorateUpgrade","Rites","script, gated (indirect)","ParryScript end heal 8 within 2.5 (heal checks)"},
        new[]{"PerilousHeightUpgrade","Rites","script, gated (indirect)","SeismicShockScript debuff variant + PerilousHeightArea spawn"},
        new[]{"HawkDiveUpgrade","Rites","script, no evidence","HeavenlyStrikeScript Weaken BuffType 2 s on landing hits"},
        new[]{"HeadlongRushUpgrade","Rites","generic (Rites range modifier), no evidence","Retribution Range x(1+BonusRange)"},
        new[]{"RiposteUpgrade","Rites","script, no evidence","ParryScript RecastBuff + slot swap to RiposteAbility (remaining + MinRecastAbilityDuration)"},
        new[]{"DuelistUpgrade","Rites","script, no evidence","ParryScript heal 4 + DuelistSlicingWindsActivate (MaxChargeGain 1 per parry)"},
        new[]{"SeismicRetributionUpgrade","Rites","script, no evidence","SeismicShockScript Rage +WeaponCharges 2, Retribution cooldown -1.5"},
        new[]{"SoaringSpeedUpgrade","Rites","script, no evidence","SeismicShockScript haste on the owner (HasteFactor 0.7, 2.5 s)"},
        new[]{"AerialStrikeUpgrade","Rites","generic (Rites recast), no evidence","recast slot 4 -> AerialStrikeAbility (Rites/Cast)"},
        new[]{"DragonMasteryUpgrade","Rites","generic (Rites recast), no evidence","recast slot 5 -> DragonPalmRecastAbility"},
        new[]{"TheTigerAndTheDragonUpgrade","Rites","generic (Rites cast object swap), no evidence","CastObject HeavenlyStrikeExtended after the ultimate"},
        new[]{"AcrobaticsUpgrade","Rites","generic (Rites slot swap + cooldown), no evidence","AcrobaticsAbility = HeavenlyStrikeExtendedAbility, CooldownReduction 1"},
    };

    static readonly List<string> Findings = new List<string> {
        "Only 261124-053721 has a Swordmaster in v410 (champion entities 38/1, 380/2, 32/3, 430/5); one rite set: OverflowingPower, PerilousHeight, BindingLight, RoyalDescent, Invigorate.",
        "ArenaDummy behaves like a champion for Raigon's hits (debuffs, knockbacks, energy); Living objects (pets, totems) take damage and give Rage but no energy.",
        "Rage (Swordmaster MaxRage 3): +1 per primary hit (SwordSlash, SlicingWinds); RetributionChannel reads it at the strike ((11+3R)*0.65^k damage, (7+2R)*0.65^k heal, BindingLight 0.5+0.3R s) and the channel end clears it, hit or miss; a round start (MountBuff) clears it. Ledger vs recorded Rage 56/59.",
        "Slicing Winds charges: OverflowingPower grants 1 charge per champion hit by the Heavenly Strike landing (SlicingWindsBuff appears on 0 -> n); each SlicingWinds release removes the live stance buff and adds SlicingWindsBuffSecond when charges remain; the projectile spawns on the next tick at the owner (0.1 m) along the aim (0 deg) with its Targets list seeded with the melee target, falloff 0.65^k for damage and heal.",
        "Heavenly Strike lands on the first tick with age >= Duration 0.55 (no look-ahead); the landing capsule (Range 2.25 ahead of the landing pose, Radius 0.5 + body) beats a circle; EnergyGain 7 per champion hit (14 for two dummies).",
        "Retribution channel strikes at ImpactDelay 0.07 without look-ahead from the pre-move pose; the 0.5 m knockback goes along the channel Direction (5 deg median) rather than radially (28 deg).",
        "Parry: every enemy direct hit (melee TargetsHit or projectile contact) on the parrying Raigon spawns ParryCounterattack on the same tick, no lockout (17-tick repeat observed); allied projectiles do not trigger it. Invigorate heals 8 at the Parry end; Weaken on the recipient halves it (as every heal: Sirius Weaken 0.5).",
        "SeismicShock: knock-up debuff (PerilousHeight variant with the rite) for StunDuration 1.4 and Knockback 2 m / 1.6 s along the flight Direction (TargetPosition error 0.26 m without input influence; KnockbackRules.Plan input influence makes it 0.87 m). The PerilousHeight debuff's expiry spawns PerilousHeightArea at the target on the same tick: landed (still IsUnHitable) target takes TargetDamage 10 without FadingSnare, other enemies within 2 m AreaDamage 16 + FadingSnare 1.2.",
        "DragonPalm: contact on this tick's step within 0.8*FakeRadius + body (11/11 recorded contacts, 1 extra); hit: Damage 10, DragonPalmKnockbackWall (5 m / 0.3 s, along the dash direction, TargetPosition rule open: 1.2 m error, |TP-P0| 4.6 m median), FadingSnare 1; a wall-collision removal (payload -659385717) deals the wall Damage 10.",
        "Wrath of the Tiger: dash contact Damage 20 and AreaSlash spawn; passes every 0.2 s ((k+1)*3/15 with look-ahead) alternate between enemies starting with the one the dash did not hit; WrathOfTheTigerTargetDebuff deals Damage 6 when it expires (spawn + 3 ticks).",
    };
    static readonly string[] LibraryRequests = {
        "KitApi: a resource effect (KitEffectKind.Rage or a generic Resource kind with a field name) and IKitContext.ResourceOf(champion, name); the Raigon kit keeps the Swordmaster Rage in its own ledger (RaigonKit.Data.RageOf) and the host must copy it to the Rage field.",
        "KitApi: an incoming-hit hook for buffs on the receiver (Trance / DirectHitCounter): today the Parry script receives OnHit(attacker) and the host must call it when the parrying champion is hit by an enemy melee or projectile.",
        "KitApi: Spawn effects should name the spawn tick offset (SlicingWinds CastProjectile appears on the next tick, AreaSpell on the same tick); the gate accepts this tick or the next.",
        "KitApi: an object query (live objects by owner/type) would let SlicingWindsProjectile read the melee's TargetsHit instead of the kit ledger.",
        "Build: DataHost.Kits.Raigon.dll compiles its own copy of Kits/KitApi.cs, as the other kits do; a host loading several kits needs KitApi in one shared assembly.",
        "Cast: the stance buff's PrimaryAttack (SlicingWindsBuff/Second) overrides slot 1 while live; cast gate 0/14 for SlicingWindsAbility is that override plus the chained-primary clock.",
        "Movement/KnockbackRules: SeismicShock's knockback (debuff KnockbackMoveFactor 0.1) is worse with Plan's input influence (0.87 m) than without (0.26 m); DragonPalmKnockbackWall TargetPosition is ~1.2 m off the dash-direction 5 m push (wall/force-curve rule).",
        "Movement/Displacement: dashes without a Radius constant (DragonPalm, Retribution: FakeRadius) get contact radius 0 in DisplacementDef; DragonPalm contacts fit 0.8*FakeRadius + body on this tick's step.",
        "Effects: healing received on a Weakened target is cut by the buff's WeakenFactor (gate applies it for heal checks); the Weaken buff's factor is not on the wire.",
        "Vitals/Sim: round start must clear kit resources (Rage); the gate resets the kit ledger when MountBuff lands on a Swordmaster.",
    };
    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat, int releases)
    {
        var table = new List<object>();
        foreach (var row in KitTable)
        {
            var keys = T.C.Keys.Where(k => k.StartsWith(row[0] + "|", StringComparison.Ordinal)).ToList();
            int n = keys.Sum(k => T.C[k][0]), p = keys.Sum(k => T.C[k][1]);
            var checks = keys.ToDictionary(k => k.Substring(row[0].Length + 1), k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = n == 0 ? "no v410 checks" : 100.0 * p / n >= 95 ? (row[2] == "promote" ? "promoted, gated" : row[2] == "exception" ? "exception, gated" : "scripted, gated") : (row[2] == "promote" ? "promoted, partial" : row[2] == "exception" ? "exception, partial" : "scripted, partial");
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p }, { "rate", Rate(p, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(34) + " " + row[2].PadRight(9) + " " + (Rate(p, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key + " " + kv.Value)));
        }
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = RaigonKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(RaigonKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        measured["DashContactPrevStep(gate)"] = DashContactPrevStep; measured["DashContactMapRadius(gate)"] = DashContactMapRadius; measured["DashContactSlack(gate)"] = DashContactSlack;
        Func<string, bool> scored = k => !k.StartsWith("(") && !k.Contains("(end kind)");
        int tn = T.C.Where(kv => scored(kv.Key)).Sum(kv => kv.Value[0]), tp = T.C.Where(kv => scored(kv.Key)).Sum(kv => kv.Value[1]);
        var others = T.C.Where(kv => kv.Key.StartsWith("(")).ToDictionary(kv => kv.Key, kv => (object)(kv.Value[1] + "/" + kv.Value[0]));
        var report = new Dictionary<string, object> {
            { "scope", "Raigon kit scripts (dataserver/Kits/Raigon) replay-seeded against every v410 recording with a Swordmaster (" + releases + " kit releases observed by the gate; 356 attributed releases in 'Battlerite - v410 attributed original releases.json'). Effects predicted by the scripts are compared with the recorded server on the same tick. Melee hit lists use the Strikes Melee component, flights the Projectile component on the recorded spawn seed; recorded TargetsHit / projectile hits drive OnHit." },
            { "replays", replays }, { "measuredSwitches", measured }, { "totals", new Dictionary<string, object> { { "checks", tn }, { "pass", tp }, { "rate", Rate(tp, tn) } } },
            { "kitTable", table }, { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "decision", r[2] }, { "evidence", r[3] } }).ToList() },
            { "unattributedRows", others }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "Rows '(not visible to the recorder)' are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes (counted in the totals). recall:* rows count recorded Raigon-owned spawns/removals explained by a prediction. ReduceCooldown and SwapAbility effects are not scored (cooldowns are not on the wire)." } };
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in T.C.Where(kv => !KitTable.Any(r => kv.Key.StartsWith(r[0] + "|", StringComparison.Ordinal)))) Out.WriteLine("  other " + kv.Key + " " + kv.Value[1] + "/" + kv.Value[0]);
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"] + " max " + ((Dictionary<string, object>)dist[kv.Key])["max"] + " n=" + kv.Value.Count);
        Out.WriteLine("total " + tp + "/" + tn + " (" + Rate(tp, tn) + "%)");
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
