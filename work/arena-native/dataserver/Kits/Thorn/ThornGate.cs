// ThornGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...]
// Replay-seeded gate for the Thorn kit scripts (Kits/Thorn/ThornKit.cs) on every v410 recording with a Thorn (only 261124-055058 has one:
// 252 attributed releases). Same host contract as AshkaGate: the gate mirrors the recorded world tick by tick, creates a KitObject for every
// Thorn-owned object a script drives (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like
// MatchSim would, and compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Thorn vs his Damage stat rise (shield-absorbed damage counts)
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted Heal on Thorn vs his Health rise (ticks where his Health fell are skipped: incoming damage)
//   shield   : predicted Shield grant vs the recipient's Shield rise
//   buffs    : predicted ApplyBuff (target, type) vs recorded Thorn-owned buff spawns on that target this tick (+ Duration, SlowFactor)
//   knockback: predicted Knockback vs recorded spawn (Duration exact, TargetPosition within 0.35 m)
//   spawns   : predicted Spawn (channel projectiles, trail) vs recorded Thorn-owned spawns (tick, start position, Range)
//   removals : predicted RemoveSelf vs recorded removals this tick; recorded scripted ends the script did not predict (endTickRecall)
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
//   melee    : Melee component hit list (owner post-move pose + synced aim) vs recorded TargetsHit
//   hand     : Evil Clutch hand position (script) vs recorded Position updates
// Scripts see the previous tick's poses (pre-move); OnRemoved runs after the tick's motion (post-move owner pose).
// Report: outputs/Data host - Thorn kit gate.json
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
using DataHost.Kits.Thorn;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class ThornGate
{
    static TextWriter Out;
    static readonly string[] V410 = { "261124-053721", "261124-055058", "261124-060238", "261126-032744", "260623-093850" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int ShieldBrokenHash = -194620140;
    /// <summary>Damage and Health stats are sent with 0.1 precision (Whiplash 14/3 = 4.67 arrives as 4.6 or 4.7).</summary>
    const double StatTol = 0.11;
    /// <summary>Host rule (measured here, not modeled by Effects/Vitals): a recipient carrying ToxicBoltDebuff (Lucie) receives 80% healing; no constant declares it (ResistanceTypeFlag 64 is shared with Ignite and Static, which do not cut healing), so it is keyed by name (Barbs 2.5 -> 2.0, Entangle 4.5 -> 3.6).</summary>
    const string HealingCutBuff = "ToxicBoltDebuff"; const double PoisonHealingFactor = 0.8;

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
    static List<EntityId> IdList(EntityState e, string f)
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
        public double Health, Shield, Energy, Damage; public bool HaveStats;
        public double LastShield, LastHealth; public bool HaveShield;
        public bool Dead, UnHitable, Immaterial, Dummy;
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
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Projectile P; public EntityId Owner;
        public HashSet<EntityId> MeleeHits;
    }

    static int Run(string[] args, string root)
    {
        var replays = V410;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Thorn kit gate.json");

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        ThornKit.Install(cat);
        var D = ThornKit.Data;
        var thornTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(@"Characters\Thorn", StringComparison.Ordinal)).Select(t => t.Id));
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
            var chars = new Dictionary<EntityId, Char>(); var thorn = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            int ticks = 0, objects = 0;
            foreach (var t in w.Ticks())
            {
                ticks++;
                ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                foreach (var e in t.Spawned)
                    if (e.Has("Health") && e.Has("MaxHealth"))
                    {
                        RetailState rs; var ct = cat.Get(e.TypeId);
                        var c = new Char { E = e, Id = Id(e), Dummy = e.TypeName == "ArenaDummy", Radius = ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                        if (e.TypeName == "Thorn") thorn.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable, IsImmaterial = c.Immaterial });
                }
                if (thorn.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !thorn.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                // aim: synced AimDirection of Thorn, overridden by the direction of a Thorn projectile spawned this tick (Ashka gate seed rule)
                foreach (var a in thorn) { Char c; if (chars.TryGetValue(a, out c)) { var ad = Vec(c.E, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) ctx.Aim[a] = V2.Norm(ad.Value); } }
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner"); var dir = Vec(e, "Direction");
                    if (o != null && thorn.Contains(o.Value) && dir.HasValue && ProjectileDef.IsProjectileFamily(cat.Get(e.TypeId))) ctx.Aim[o.Value] = V2.Norm(dir.Value);
                }

                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner");
                    if (o == null) continue;
                    EntityId champ;
                    if (thorn.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                foreach (var e in t.Updated) { Live lu; if (live.TryGetValue(e, out lu) && lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e, lu.O.Type); }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // 1. OnTick for objects live before this tick
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); HandCheck(l, t); }
                // 2. new objects: OnSpawn + OnTick
                foreach (var e in spawnedOwned)
                {
                    var type = cat.Get(e.TypeId); var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (ProjectileDef.IsProjectileFamily(type) && thornTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live);
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e, type);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                    if (MeleeDef.IsMelee(type)) { l.MeleeHits = new HashSet<EntityId>(); ScoreMelee(l, e, type, champ, chars, ctx, t); }
                }
                // 3. contacts: melee hit lists (recorded TargetsHit, new entries on later updates), projectile flights and recorded projectile hits
                foreach (var l in live.Values.ToList())
                {
                    if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                    if (l.MeleeHits != null && l.O != null)
                    {
                        var hits = IdList(l.E, "TargetsHit"); var g = Ref(l.E, "GrippedTarget"); if (g.HasValue && !hits.Contains(g.Value)) hits.Insert(0, g.Value);
                        foreach (var h in hits)
                        {
                            if (l.MeleeHits.Contains(h)) continue;
                            var view = ctx.Views.FirstOrDefault(v => v.Id == h); if (view.Id != h) continue;
                            l.MeleeHits.Add(h);
                            if (t.Ms > l.O.SpawnMillis) Measure(l.Type + " TargetsHit added after the spawn tick (ticks)", (t.Ms - l.O.SpawnMillis) / 34.0);
                            ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
                        }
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
                    else if (tf == null && l.P != null && !rem.Fields.Any(f => f.Hash == -1913042087 || f.Hash == -6723727))
                    {
                        // removal without a Target field (EntanglingRootsProjectile guideContact payload -613507725): the component's own hit decides
                        var pr = l.P.Removal;
                        bool hit = pr != null && pr.Kind == RemovalKind.Hit && Math.Abs(pr.Millis - t.Ms) <= 70;
                        Check(l.Type, "flight:untargetedRemovalIsComponentHit", hit, "t" + t.Number + " predicted " + (pr == null ? "none" : pr.ToString()) + " payload " + string.Join(",", rem.Fields.Select(f => (f.Name ?? f.Hash.ToString()) + "=" + f.Value)));
                        if (hit)
                        {
                            Measure(l.Type + " untargeted removal - component hit (ms)", t.Ms - pr.Millis);
                            var view = ctx.Views.FirstOrDefault(v => v.Id == pr.Target);
                            if (view.Id == pr.Target) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                        }
                    }
                }
                // 4. post-move: OnMoved, then removals
                ctx.PostMove = true;
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    if (l.O != null)
                    {
                        var rem = kv.Value.Record;
                        string why = rem.Fields.Any(f => f.Name == "Interrupted") ? "Interrupted" : rem.Fields.Any(f => f.Name == "LastTick") ? "LastTick" : rem.Fields.Any(f => f.Hash == ShieldBrokenHash) ? "ShieldBroken" : rem.Fields.Any(f => f.Hash == 236468642) ? "Replaced" : rem.Fields.Count == 0 ? "Expired" : "Other";
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, thorn, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D);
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
                Advance(chars, t);
            }
            if (thorn.Count > 0) Out.WriteLine(rn + ": Thorn " + string.Join(",", thorn) + " ticks " + ticks + " scripted objects " + objects);
            else Out.WriteLine(rn + ": no Thorn");
            if (thorn.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "thorns", thorn.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    /// <summary>Gate host emulation of counter buffs (see Compare); variant HostCounters=0 disables it.</summary>
    static bool HostCounters = true;
    static void SetVariant(string kv)
    {
        if (kv.StartsWith("HostCounters")) { HostCounters = !kv.EndsWith("=0"); return; }
        var p = kv.Split('='); bool v = p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase);
        var f = typeof(ThornKit.Measured).GetField(p[0]); if (f != null && f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv)); else if (f != null) f.SetValue(null, v); else Out.WriteLine("unknown variant " + p[0]);
    }

    static KitEffect Marker(Live l) { return new KitEffect { Kind = (KitEffectKind)(-1), Cause = l.O != null ? l.O.Id : Id(l.E), Note = l.Type }; }
    static Vector2 CurrentPos(Char c) { var m = c.E.Movement; if (m != null && m.HasPosition) return m.Position; var fp = Vec(c.E, "Position"); return fp ?? c.Pos; }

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
            else { var fp = Vec(e, "Position"); if (fp.HasValue) { c.Pos = fp.Value; c.HasPos = true; } }
            c.Health = F(e, "Health", c.Health); c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.Dead = F(e, "IsDead", 0) != 0 || F(e, "Health", 1) <= 0; c.UnHitable = F(e, "IsUnHitable", 0) != 0; c.Immaterial = F(e, "IsImmaterial", 0) != 0;
        }
    }

    // ------------------------------------------------------------ flights (Projectile component, replay seed)
    static void StartFlight(EntityState e, RetailType type, EntityId champ, int ms, Dictionary<EntityState, Live> live)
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
        bool wall = rem.Fields.Any(f => f.Hash == -6723727);
        bool range = rem.Fields.Any(f => f.Hash == -1913042087);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : "other";
        if (!isChar && wall) kind = "wall";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr + " payload " + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString()))); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : kind == "wall" ? pr.Kind == RemovalKind.Wall : pr.Kind == RemovalKind.RangeEnd);
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // ------------------------------------------------------------ melee (Strikes Melee component vs recorded TargetsHit)
    static void ScoreMelee(Live l, EntityState e, RetailType type, EntityId champ, Dictionary<EntityId, Char> chars, Ctx ctx, ReplayTick t)
    {
        Char oc; if (!chars.TryGetValue(champ, out oc)) return;
        var def = MeleeDef.For(type);
        var aim = Vec(oc.E, def.AimField) ?? Vec(oc.E, "AimDirection");
        if (!aim.HasValue) return;
        var m = Melee.Spawn(def, Id(e), champ, l.O.Team, CurrentPos(oc), V2.Norm(aim.Value), ctx);
        var rec = new HashSet<EntityId>(IdList(e, "TargetsHit").Where(chars.ContainsKey));
        if (def.IsGrip)
            foreach (var h in rec) { Char hc; if (!chars.TryGetValue(h, out hc)) continue; var gr = Ref(e, "GrippedTarget"); bool g = gr.HasValue && gr.Value == h;
                Measure("grip diag: " + (g ? "gripped" : "not gripped") + " " + hc.E.TypeName + " |owner-target| post-move (m)", V2.Dist(CurrentPos(oc), CurrentPos(hc)));
                Measure("grip diag: " + (g ? "gripped" : "not gripped") + " " + hc.E.TypeName + " |owner-target| pre-move (m)", V2.Dist(oc.Pos, hc.Pos)); }
        var pred = new HashSet<EntityId>(m.TargetsHit.Where(chars.ContainsKey));
        Check(type.Name, "melee:targetsHit", rec.SetEquals(pred), "t" + t.Number + " recorded [" + string.Join(",", rec) + "] predicted [" + string.Join(",", pred) + "]");
    }

    // ------------------------------------------------------------ Evil Clutch hand path
    static void HandCheck(Live l, ReplayTick t)
    {
        if (l.Type != "EvilClutch" || !t.Updated.Contains(l.E)) return;
        var rec = Vec(l.E, "Position"); if (!rec.HasValue) return;
        var pred = l.O.Get("pos", rec.Value);
        double err = V2.Dist(rec.Value, pred);
        Measure("EvilClutch hand position error (m)", err);
        Check(l.Type, "hand:position<=0.25", err <= 0.25, "t" + t.Number + " err " + err.ToString("0.00") + " age " + (t.Ms - l.O.SpawnMillis));
    }

    // ------------------------------------------------------------ comparison
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) {
        "DireThornsChannel", "ThornBarrageChannel", "BurrowAlternate", "DeadRoots", "WhiplashAlternate", "RootNetworkSelfBuff", "BarbedHuskBuff",
        "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> thorn, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, ThornData D)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        // host emulation: hits on a target holding a counter self-buff (a buff type declaring the Triggered state, e.g. ElectricShield) are negated
        // by the host's hit resolution (not by the kit). Drop those effects and the Energy/Heal of the same object when all its hits were countered.
        if (HostCounters)
        {
            Func<EntityId, bool> countering = id => ctx.BuffsOn(id).Any(b => { RetailType bt; return b.Owner == id && cat.TryGet(b.TypeId, out bt) && bt.Is("Buff") && bt.States.ContainsKey("Triggered"); });
            var hitKinds = new[] { KitEffectKind.Damage, KitEffectKind.ApplyBuff, KitEffectKind.Knockback };
            Func<string, bool> counterable = n => { var ct = cat.Find(n); return ct != null && (ct.Is("Melee") || ct.Is("Projectile") || ct.Bool("IsMeleeAttack")); };
            var countered = new HashSet<EntityId>(effects.Where(kv => hitKinds.Contains(kv.Value.Kind) && counterable(kv.Key) && !thorn.Contains(kv.Value.Target) && countering(kv.Value.Target)).Select(kv => kv.Value.Target));
            if (countered.Count > 0)
            {
                var causes = effects.Where(kv => kv.Value.Kind == KitEffectKind.Damage).GroupBy(kv => kv.Value.Cause).Where(g => g.All(kv => countered.Contains(kv.Value.Target))).Select(g => g.Key).ToList();
                foreach (var kv in effects.Where(kv => (hitKinds.Contains(kv.Value.Kind) && counterable(kv.Key) && countered.Contains(kv.Value.Target)) || ((kv.Value.Kind == KitEffectKind.Energy || kv.Value.Kind == KitEffectKind.Heal) && causes.Contains(kv.Value.Cause) && kv.Value.Note == null)))
                    T.Add("(host: hit countered by the target)|" + kv.Key + " " + kv.Value.Kind, true);
                effects = effects.Where(kv => !((hitKinds.Contains(kv.Value.Kind) && counterable(kv.Key) && countered.Contains(kv.Value.Target)) || ((kv.Value.Kind == KitEffectKind.Energy || kv.Value.Kind == KitEffectKind.Heal) && causes.Contains(kv.Value.Cause) && kv.Value.Note == null))).ToList();
            }
        }

        foreach (var a in thorn)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sh = F(c.E, "Shield", 0), hp = F(c.E, "Health", 0);
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Shield = sh; c.LastHealth = hp; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, dh = hp - c.LastHealth;
            var mine = c.Pending.Concat(effects.Where(kv => kv.Value.Source == a)).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.Dummy; };
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < StatTol, "t" + t.Number + " dDamage " + dd.ToString("0.##") + " predicted " + pd.ToString("0.##") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe);
            }
            // heal: predicted Heal on Thorn vs Health rise, capped by MaxRecoveryHealth; ticks where Health fell are incoming damage (skipped)
            double ph = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            if (ph > 0 && dh >= -0.001)
            {
                double factor = ctx.BuffsOn(a).Any(b => Name(cat, b.TypeId) == HealingCutBuff) ? PoisonHealingFactor : 1.0;
                double cap = F(c.E, "MaxRecoveryHealth", F(c.E, "MaxHealth", 9999)); double want = Math.Min(ph * factor, Math.Max(0, cap - c.LastHealth));
                var hc = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Key).Distinct().ToList();
                if (want > 0.01) Measure("heal ratio dHealth/predicted (" + (hc.Count == 1 ? hc[0] : "mixed") + ")", dh / want);
                Check(hc.Count == 1 ? hc[0] : "(mixed)", "heal", Math.Abs(dh - want) < StatTol, "t" + t.Number + " dHealth " + dh.ToString("0.##") + " predicted " + want.ToString("0.##") + " buffs on Thorn [" + string.Join(",", ctx.BuffsOn(a).Select(b => Name(cat, b.TypeId))) + "]");
            }
            c.Damage = dmg; c.Energy = en; c.Shield = sh; c.LastHealth = hp;
        }
        // shields: predicted Shield grant vs the recipient's Shield rise this tick (any character)
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Shield))
        {
            Char tc; if (!chars.TryGetValue(kv.Value.Target, out tc)) continue;
            if (!tc.Visible) { T.Add("(not visible to the recorder)|" + kv.Key + " shield", true); continue; }
            double sh = F(tc.E, "Shield", 0), prev = tc.HaveShield ? tc.LastShield : 0;
            double absorbed = effects.Where(x => x.Value.Kind == KitEffectKind.Damage && x.Value.Target == kv.Value.Target).Sum(x => x.Value.Amount);   // same-tick hits land on the new shield
            double want = Math.Max(0, kv.Value.Amount - absorbed);
            Check(kv.Key, "shield" + (thorn.Contains(kv.Value.Target) ? "(self)" : "(other)"), Math.Abs(sh - prev - want) < 1.0 || Math.Abs(sh - want) < 1.0 || Math.Abs(sh - prev - kv.Value.Amount) < StatTol, "t" + t.Number + " Shield " + prev + " -> " + sh + " predicted +" + kv.Value.Amount + " (" + kv.Value.Note + ")");
        }
        foreach (var c in chars.Values) { c.LastShield = F(c.E, "Shield", c.LastShield); c.HaveShield = true; }

        // buffs: predicted ApplyBuff / Knockback vs recorded owned buff spawns
        var used = new HashSet<EntityState>();
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Source) || !visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + " ownerDist " + PreDist(ctx, ef.Source, ef.Target) + " targetBuffs [" + string.Join(",", ctx.BuffsOn(ef.Target).Select(b => Name(cat, b.TypeId))) + "]" + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.ApplyBuff && ef.Note == "Slow") Check(kv.Key, "slowFactor", Math.Abs(F(m, "SlowFactor", -1) - ef.Amount) < 0.006, "recorded " + F(m, "SlowFactor", -1));
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition");
                Char tk; if (!tp.HasValue || !chars.TryGetValue(ef.Target, out tk)) continue;
                var p0 = CurrentPos(tk);
                double err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount);
                Measure(kv.Key + " knockback TargetPosition error, P0 post-move (m)", err);
                Measure(kv.Key + " knockback TargetPosition error, P0 pre-move (m)", V2.Dist(tp.Value, ef.Position));
                Measure(kv.Key + " knockback |TargetPosition - P0post| recorded (m)", V2.Dist(tp.Value, p0));
                Measure(kv.Key + " knockback distance predicted (m)", ef.Amount);
                Char oc; if (chars.TryGetValue(ef.Source, out oc)) Measure(kv.Key + " knockback |owner - TargetPosition| recorded (m)", V2.Dist(tp.Value, CurrentPos(oc)));
                Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00") + " recorded |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00") + " predicted " + ef.Amount.ToString("0.00"));
                if (m.Has("LerpFactor") && ef.TypeId == D.GripKnockback) { float lf = (float)F(m, "LerpFactor", -1); Measure(kv.Key + " LerpFactor - |TP-P0|/MaxLerpRange", lf - V2.Dist(tp.Value, p0) / cat.Get(D.ControlBuff).Single("MaxLerpRange")); }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e)) continue;
            var o = Ref(e, "Owner"); EntityId champ; if (o == null) continue;
            if (!thorn.Contains(o.Value) && !(owned.TryGetValue(o.Value, out champ))) continue;
            if (CastObjects.Contains(e.TypeName)) continue;
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ownerDist " + PreDist(ctx, o.Value, Ref(e, "Target") ?? default(EntityId)) + " ability " + abn + " duration " + F(e, "Duration", -1));
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);
        // Lurker (rite constant change): cast BurrowAlternate Duration = Duration + BonusDuration
        foreach (var e in spawnedBuffs.Where(x => x.TypeId == D.Burrow && Name(cat, TypeRef(x, "AbilityType")) == "BurrowAlternateAbility"))
        {
            var o = Ref(e, "Owner"); if (o == null || !thorn.Contains(o.Value)) continue;
            float want = D.BurrowDuration(ctx, o.Value, false);
            Check("LurkerUpgrade", "duration(cast BurrowAlternate)", Math.Abs(F(e, "Duration", -1) - want) < 0.006, "t" + t.Number + " recorded " + F(e, "Duration", -1) + " predicted " + want);
        }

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
        }
        foreach (var e in spawnedOwned)
        {
            if (usedS.Contains(e)) continue;
            if (e.TypeName == "DireThornsProjectile" || e.TypeName == "ThornBarrageProjectile" || e.TypeName == "DeadRootsLineArea" || e.TypeName == "CreepingRootsProjectile")
                Check("recall:" + e.TypeName, "spawnExplained", false, "t" + t.Number + " unpredicted " + e.TypeName);
        }
        foreach (var e in usedS) T.Add("recall:" + e.TypeName + "|spawnExplained", true);

        // removals
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveSelf))
        {
            bool rec = removedBy.Keys.Any(e => Id(e) == kv.Value.Target);
            Check(kv.Key, "removeSelf:" + kv.Value.Note, rec, "t" + t.Number + " predicted " + kv.Value.Note + " removal of " + kv.Value.Target + " not recorded this tick");
        }
        foreach (var kv in removedBy)
        {
            var e = kv.Key; var rem = kv.Value.Record;
            EntityId champ; if (!owned.TryGetValue(Id(e), out champ)) continue;
            var s = KitRegistry.Get(e.TypeId);
            bool scriptedEnd = s is BarbsScript || s is VolleyChannelScript || s is DeadRootsLineScript || s is EntangleScript || s is WhiplashScript || s is EvilClutchScript;
            if (!scriptedEnd) continue;
            bool other = rem.Fields.Any(f => f.Name != "LastTick");
            if (other) continue;   // replaced / shield broken / target died: BuffSystem, not the script
            bool predicted = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveSelf && x.Value.Target == Id(e));
            Check(e.TypeName, "endTickRecall", predicted, "t" + t.Number + " payload " + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString())));
        }
    }

    static string PreDist(Ctx ctx, EntityId a, EntityId b) { Vector2 p, q; return ctx.TryPosition(a, out p) && ctx.TryPosition(b, out q) ? V2.Dist(p, q).ToString("0.00") : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    // object, family, decision (script | exception | rite | -), mechanism [, exact check keys ';'-separated when the row scores other objects' checks].
    static readonly string[][] KitTable = {
        new[]{"RootClaw","Strikes","script","Melee component cone hit list (generic; MeleeLifeTime 0 = removal on spawn+1, Strikes exception registered); hit: DamageList[0] 13 + EnergyGain 6"},
        new[]{"RootClawSecond","Strikes","script","Melee component cone; hit: DamageList[1] 13 + EnergyGain 6"},
        new[]{"RootClawThird","Strikes","script","Melee component line (UseLineCollision, Strikes exception registered); hit: DamageList[2] 16 + EnergyGain 6; IsGrip: first hit gripped (control buff on Thorn + RootClawKnockback pull d = min(KnockbackRange, |owner-target| - radii), Duration = 0.2 + 0.05 d, LerpFactor = d / MaxLerpRange); no grip: control buff at claw end (MeleeLifeTime 0.25); Healing 6 goes to allies (0/7 owner rises)"},
        new[]{"RootClawExtended","Strikes","script","Branch Out chain (RootClawExtended/Second/Third, Range x1.2, +BonusDamage on the grip): same script, not equipped in v410"},
        new[]{"DireThornsChannel","Effects","script","channel Ticks (TickOnImpact, n=2, first on spawn+1) fire DireThornsProjectile from the owner's post-move pose + SpawnOffset 0.5 along the aim, Range 8.5; LastTick removal"},
        new[]{"ThornBarrageChannel","Effects","script","EX channel (n=4, ThornBarrageProjectile): same script, no v410 cast"},
        new[]{"DireThornsProjectile","Projectile","script","Projectile component flight (generic); hit: Damage 12 + EnergyGain 5 + Barbs"},
        new[]{"Barbs","Effects","script","Ticks DoT (TickOnImpact False, (k+1)D/n): Damage 6/4 = 1.5 per tick to the target, Healing 10/4 = 2.5 per tick to Thorn; DestroyAfterTicks"},
        new[]{"EntanglingRootsProjectile","Projectile","script","Projectile component flight (guideContact removal exception registered: payload has no Target; the component hit decides, 17/17 same tick); hit: Damage 8 + EnergyGain 8 + EntanglingRootsBuff"},
        new[]{"EntanglingRootsBuff","Effects","script","root buff: ShieldAmount 20 on the rooted target (the projectile's own damage lands on it the same tick); Ticks (TickOnImpact, n=4) heal Thorn 16/4 (+Sinister Sap 2/4); Sinister Sap deals 12/4 to the target"},
        new[]{"EvilClutch","(none)","script","BaseObject hand: synced Position, PreWaitTime 0.9 s (plain age), returns at Speed 22 toward the owner; Strangling Grasp root at return start (Radius 2, 1.5 s); contact (Radius 0.9 + target radius, once): Damage 12 + EnergyGain 5 + Knockback 39 along the hand heading by |owner-target| - IntededDistance 1.25 (post-move poses), Duration 0.08 s/m wire-truncated; Whiplash RecastBuff on first hit; DespawnRange 0.5 removal"},
        new[]{"WhiplashAlternate","Effects","script","PBAoE pulse buff (TickOnImpact, n=3 over 0.3 s): enemies within Radius 2.2 + radius take Damage 14/3, Knockback 39 0.35 m/0.1 s owner->target, Barbs"},
        new[]{"BurrowAlternate","Effects","script","end of burrow (not interrupted): eruption Radius 1.45 + radius: Damage 14, EnergyGain 6 (+Subterranean 3) per enemy, FlyingStun DebuffDuration 0.25; descent/ascent haste = Effects fold"},
        new[]{"DeadRoots","Movement","script","TravelBuff (Movement); trail AreaSpell at the start pose; path Radius 1.5 swept per tick from spawn+1, hit once: Damage 16; No Escape: BurrowAlternate on arrival (Duration 1.75 - 0.5 + Lurker 0.5)"},
        new[]{"DeadRootsLineArea","Strikes","script","trail line StartPosition-Position (synced, growing), Ticks (k+1)D/n n=8 over 3.5 s: Damage 8 per tick; Slow (0.4, 0.5 s) created only when the target carries no Slow from Thorn (refreshed Slows outlive their Duration)"},
        new[]{"RootNetworkSelfBuff","Movement","script","TravelBuff (Movement); allies within PullRadius 2.5 get RootNetworkAllyBuff; arrival DamageRadius 2: Damage 16 + FlyingStun 0.5 (2 casts in v410, no enemy or ally in range)"},
        new[]{"BarbedHuskBuff","Effects","script","ShieldAmount 50 on spawn (gated); retaliation (holder hit: Damage 10 within Radius 4, MinimumTriggerTime 0.3) needs a KitApi holder-hit hook: registered exception"},
        new[]{"RootClawControlBuff","Effects","script","emitted by the RootClaw script (grip on hit, miss at claw end), Duration 0.25","RootClawThird|buff:RootClawControlBuff;RootClawThird|duration:RootClawControlBuff;recall:RootClawControlBuff|explained"},
        new[]{"RootClawKnockback","Movement","exception","motion LerpBetweenCurves(ForceCurve, ForceCurve2, LerpFactor) stays a Movement exception; TargetPosition/Duration/LerpFactor from the RootClaw script","RootClawThird|knockback:RootClawKnockback;RootClawThird|duration:RootClawKnockback;RootClawThird|knockback:targetWithin0.35;recall:RootClawKnockback|explained"},
        new[]{"StranglingGraspUpgrade","Rites","rite","EvilClutch script: Immobilize (DebuffType) RootDuration 1.5 within Radius 2 of the hand at return start","EvilClutch|buff:Immobilize;EvilClutch|duration:Immobilize;recall:Immobilize|explained"},
        new[]{"WhiplashUpgrade","Rites","rite","EvilClutch script: RecastBuff (RecastDuration 2) on the first hit; recast ability = Cast RecastSpec","EvilClutch|buff:RecastBuff;EvilClutch|duration:RecastBuff;recall:RecastBuff|explained"},
        new[]{"NoEscapeUpgrade","Rites","rite","DeadRoots script: BurrowAlternate on arrival, Duration + DurationModifier","DeadRoots|buff:BurrowAlternate;DeadRoots|duration:BurrowAlternate"},
        new[]{"LurkerUpgrade","Rites","rite","BurrowAlternate Duration + BonusDuration 0.5 (constant change, Rites engine)"},
        new[]{"SinisterSapUpgrade","Rites","rite","EntangleScript: Damage 12/4 per tick to the target, BonusHealing 2/4 to Thorn (CooldownReduction not scored)","EntanglingRootsBuff|damage;EntanglingRootsBuff|heal"},
        new[]{"recall:","(all)","-","recorded Thorn-owned buff and spawn objects (cast objects excluded) explained by a same-tick prediction"},
    };

    static readonly string[] Findings = {
        "Only one v410 recording (261124-055058) has a Thorn: 4 champion entities (one per round), 252 attributed releases; rites Strangling Grasp, Lurker, Whiplash, No Escape, Sinister Sap on 242 releases. Barrage, Root Network hits, Barbed Husk retaliation, Branch Out, Creeping Roots, Parasitic Stems, Neurotoxin, Hamstring Briars, Subterranean, Fearsome Uprootal, Treacherous Roots, Regrowth, Acupuncture and Bramble Scramble have no v410 evidence.",
        "Evil Clutch (ported TeamArenaClutch, confirmed): the hand waits PreWaitTime on the plain age (with the one-frame look-ahead every position is one 22 m/s step = 0.75 m ahead); return at Speed 22 toward the owner: hand Position within 0.25 m on 581/582 updates (median 0.015 m). Pull along the hand's heading by |owner - target| - IntededDistance from post-move poses: TargetPosition 20/20 within 0.35 m (median 0.025 m; along target->owner median 0.23 m, 12/20), Duration 19/19 (pre-move poses 10/19).",
        "Root grip pull (ported TeamArenaGrip, confirmed): d = min(KnockbackRange, |owner - target| - owner radius - target radius), Duration = trunc2(KnockbackBaseDuration + KnockbackDurationPerDistance d) (6/8, 2 off by 0.01 s), LerpFactor = d / MaxLerpRange (residual median 0.002), TargetPosition 8/8 within 0.35 m.",
        "Root grip selection is open: ArenaDummies and even the RiteOfBones orb are gripped (10 cases), but 6 dummy hits and 1 champion hit at overlapping distances are not; the control buff then appears at the claw end (MeleeLifeTime). Gripping any first hit scores 22/29 control buffs (champions only: 18/29).",
        "Dire Thorns: projectiles start from the owner's post-move pose + Direction * SpawnOffset.y (median 0.008 m, 63/66 within 0.05 m; pre-move pose median 0.08 m, 9/66), at TickOnImpact times with the first on spawn+1; synced Range = Range - SpawnOffset.y (66/66).",
        "Ticks amounts: Barbs, Whiplash and Entangle split the constant over TickCount (Barbs 4 x 1.5 = Damage 6, Whiplash 3 x 4.67 = 14, Entangle heal 4 x 4.5 = 16 + Sap 2); the Dead Roots trail deals its Damage 8 every tick (27/27). Ticks rule as Ashka: age + next frame >= time - 0.5 ms (sweep: 0.5 ms best; -2/-5/-10/+5 ms and a previous-frame look-ahead worse). About 9 Barbs ticks still land one world tick later than predicted.",
        "Damage and Health stats are sent with 0.1 precision (Whiplash 4.67 arrives as 4.6/4.7): stat checks use 0.11 tolerance.",
        "Healing received is cut to 80% while Thorn carries Lucie's ToxicBoltDebuff (Barbs 2.5 -> 2.0, Entangle 4.5 -> 3.6; no constant declares it, ResistanceTypeFlag 64 is shared with Ignite/Static which do not cut healing). With that host rule: Barbs heal 154/163, Entangle heal 47/48.",
        "Entangling Roots: ShieldAmount 20 is granted to the rooted enemy and the projectile's own Damage 8 lands on it the same tick (Shield +12; 15/16). Its projectile removal carries payload -613507725 with no Target; the Projectile component's own hit is on the same tick in 17/17 cases.",
        "Hits on a target holding a counter self-buff (a buff type declaring the Triggered state: Freya's ElectricShield) are negated for Melee, Projectile and IsMeleeAttack sources (Whiplash 30/37 -> 30/31, Root Claw, Dire Thorns) but not for the Clutch hand, the Dead Roots trail or (once) Entangling Roots. Emulated in the gate as host hit resolution (rows '(host: hit countered by the target)').",
        "Dead Roots: no path hit on the TravelBuff spawn tick (7/8 vs 6/8); trail spawned at the start pose (0.009 m); the trail Slow is re-created only when the target carries none from Thorn: a refreshed Slow outlives its synced Duration (0.5 s Slow removed after 0.95 s), 12/15 (the 3 misses are on a target holding ElectricShield).",
        "Burrow eruption: Radius 1.45 + radius, Damage 14, EnergyGain 6 per enemy, FlyingStun 0.25 s; No Escape BurrowAlternate Duration 1.75 = 1.75 - 0.5 + Lurker 0.5 (6/6), cast Burrow 2.25 = 1.75 + Lurker 0.5.",
        "RootClawThird Healing 6 is never seen on Thorn (0/7 owner Health rises on grip hits): treated as an ally heal (unverified; no ally was hit in v410).",
    };
    static readonly string[] LibraryRequests = {
        "KitApi: a holder-hit hook (e.g. OnHolderHit(ctx, buff, attacker, amount, isMelee, isProjectile)) so buff scripts can react to their target taking a direct hit: Barbed Husk retaliation (Damage 10, Radius 4, MinimumTriggerTime 0.3, Acupuncture Barbs) is unscripted without it.",
        "KitApi: KitEffect has no field for extra synced spawn state (RootClawKnockback LerpFactor, No Escape burrow IsLesserBurrow/DescentDuration); add a small StateBag payload on Spawn/Knockback/ApplyBuff effects.",
        "KitApi: OnTick sees pre-move poses only; Thorn needs post-move poses for channel projectile starts and Clutch pulls (emitted from OnMoved, which works): document that effects emitted in OnMoved are applied on the same tick.",
        "KitApi/host: an IKitContext query IsCountering(target, sourceType) (or the host filtering effects) for counter buffs; scripts that search targets themselves (WhiplashAlternate) cannot see counters today.",
        "Effects/Vitals: ToxicBoltDebuff's healing-received x0.8 is not in data or any library; add it to the heal fold (gate-side host rule for now).",
        "Effects/Strikes: counter buffs (types declaring the Triggered state, e.g. ElectricShield) negate Melee/Projectile/IsMeleeAttack hits before kit OnHit (not AreaObject/BaseObject hits); needs a library rule.",
        "Movement: RootClawKnockback LerpBetweenCurves(ForceCurve, ForceCurve2, LerpFactor) motion stays a registered exception; the kit provides TargetPosition, Duration and LerpFactor.",
        "Projectile: DeadRootsLineArea projectile blocking (ProjectileBlockRadius 1.6, DestroyProjectileDistance 0.8, CustomCollisionCheck) and EntanglingRootsProjectile guideContact remain Projectile-library exceptions.",
        "Shared Ticks helper: Ashka and Thorn kits each carry a copy; move it to a library (e.g. Effects) once the ~3% late TickOnImpact=False ticks (Barbs) are understood.",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        foreach (var row in KitTable)
        {
            var exact = row.Length > 4 ? new HashSet<string>(row[4].Split(';')) : null;
            var keys = T.C.Keys.Where(k => exact != null ? exact.Contains(k) : row[0].EndsWith(":") ? k.StartsWith(row[0], StringComparison.Ordinal) : k.StartsWith(row[0] + "|", StringComparison.Ordinal)).ToList();
            int n = keys.Sum(k => T.C[k][0]), p = keys.Sum(k => T.C[k][1]);
            var checks = keys.ToDictionary(k => exact != null || row[0].EndsWith(":") ? k : k.Substring(row[0].Length + 1), k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            double rate = n == 0 ? 0 : 100.0 * p / n;
            string kind = row[2] == "exception" ? "exception" : row[2] == "rite" ? "rite" : "scripted";
            string status = n == 0 ? (row[2] == "exception" ? "exception (registered)" : kind + ", no v410 evidence") : kind + (rate >= 95 ? ", gated" : ", partial");
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p }, { "rate", Rate(p, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(28) + " " + row[2].PadRight(9) + " " + (Rate(p, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key + " " + kv.Value)));
        }
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "min", Math.Round(l[0], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = ThornKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(ThornKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int tn = T.C.Where(kv => !kv.Key.StartsWith("(", StringComparison.Ordinal)).Sum(kv => kv.Value[0]), tp = T.C.Where(kv => !kv.Key.StartsWith("(", StringComparison.Ordinal)).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Thorn kit scripts (dataserver/Kits/Thorn) replay-seeded against every v410 recording with a Thorn. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; melee hit lists use the Strikes Melee component; scripts receive OnHit for the recorded TargetsHit / projectile Target." },
            { "total", new Dictionary<string, object> { { "checks", tn }, { "pass", tp }, { "rate", Rate(tp, tn) } } },
            { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "Rows '(not visible to the recorder)' are predictions whose owner or target was out of the recording client's sight. '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes. recall:* rows count recorded Thorn-owned buff spawns (cast objects excluded) explained by a prediction on the same tick." } };
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": n " + kv.Value.Count + " median " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"]);
        Out.WriteLine("total " + tp + "/" + tn);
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
