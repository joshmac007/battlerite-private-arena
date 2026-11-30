// FreyaGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...]
// Replay-seeded gate for the Freya kit scripts (Kits/Freya/FreyaKit.cs) on every v410 recording with a Ravener (Freya; retail folder
// Characters\Ravener). Only 261124-055058 has one (4 Ravener entities over the rounds, 345 attributed releases).
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Freya-owned object a script drives
// (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like MatchSim would, and compares the
// emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Freya vs her Damage stat rise (dummy targets: dummy Health drop)
//   energy   : predicted EnergyGain vs her Energy rise (ticks where Energy fell = EX spend are skipped)
//   buffs    : predicted ApplyBuff (target, type) vs recorded Freya-owned buff spawns on that target this tick (+ Duration, Static Stacks)
//   knockback: predicted Knockback vs recorded spawn (type, Duration exact, TargetPosition distance)
//   consume  : predicted RemoveBuff vs recorded removal of that buff type on the target this tick
//   shield   : predicted Shield grant vs her Shield rise (exact on ticks without enemy damage, else consistent with the enemies' Damage rise)
//   recall   : recorded Freya-owned buff spawns explained by a prediction on the same tick
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
// Hit inputs (the host's component events): projectile hits = recorded removal Target (flight scored separately); melee hits = the
// recorded TargetsHit list (Strikes gate: BashCombo 245/246, ChargedStrike 30/30); Electric Shield triggers = enemy projectiles removed
// with a reference to the shield (Negated) or Target = the protected character, and enemy melee whose TargetsHit holds the protected
// character; wall stops = removal payload -659385717.
// Report: outputs/Data host - Freya kit gate.json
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
using DataHost.Kits.Freya;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class FreyaGate
{
    static TextWriter Out;
    static readonly string[] V410 = { "261124-053721", "261124-055058", "261124-060238", "261126-032744", "260623-093850" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642;
    const string Champion = "Ravener";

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
    static double F(EntityState e, string f, double def = double.NaN)
    {
        GameValue v; if (!e.TryGet(f, out v)) return def;
        try { switch (v.Type) { case GameValueType.Float: { float x = v; return x; } case GameValueType.Int: { int x = v; return x; } case GameValueType.Bool: { bool x = v; return x ? 1 : 0; } } } catch { }
        return def;
    }
    static Vector2? Vec(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; var m = VecRx.Match(v.ToString()); if (!m.Success) return null; return new Vector2(float.Parse(m.Groups[1].Value, Inv), float.Parse(m.Groups[2].Value, Inv)); }
    static int TypeRef(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return 0; var m = NumRx.Match(v.ToString()); return m.Success ? int.Parse(m.Value) : 0; }
    static EntityId Id(EntityState e) { return new EntityId(e.Index, e.Generation); }
    static List<EntityId> Hits(EntityState e) { var it = e.GetItems("TargetsHit"); var l = new List<EntityId>(); if (it == null) return l; foreach (var x in it) { if (x == null) continue; var id = ParseId(x.ToString()); if (id.HasValue) l.Add(id.Value); } return l; }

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
        public Vector2 Pos, PrevPos; public bool HasPos, HasPrev; public Vector2? Aim;
        public double Health, Shield, Energy, Damage, DmgStat = double.NaN; public bool HaveStats;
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
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Projectile P; public EntityId Owner;
        public HashSet<EntityId> MeleeSeen;
    }

    static int Run(string[] args, string root)
    {
        var replays = V410;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Freya kit gate.json");

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        FreyaKit.Install(cat);
        var D = FreyaKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(FreyaData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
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
            var chars = new Dictionary<EntityId, Char>(); var freya = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();   // object -> Freya champion
            var anyOwner = new Dictionary<EntityId, EntityId>(); // any object -> its champion (for enemy attackers)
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
                        if (e.TypeName == Champion) freya.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                // owner chain of every object (enemy attackers of an Electric Shield)
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner"); if (o == null) continue;
                    EntityId ch; anyOwner[Id(e)] = chars.ContainsKey(o.Value) ? o.Value : anyOwner.TryGetValue(o.Value, out ch) ? ch : o.Value;
                }
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    // ArenaDummy has no synced position: kept for seeded (melee/projectile) hits, far away for area tests
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (freya.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !freya.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner"); var dir = Vec(e, "Direction");
                    if (o != null && freya.Contains(o.Value) && dir.HasValue && V2.Len(dir.Value) > 0.1f) ctx.Aim[o.Value] = V2.Norm(dir.Value);
                }
                // the champion's synced AimDirection (previous tick's value = the server's aim when this tick's objects were created)
                foreach (var f in freya) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue && UseSyncedAim) ctx.Aim[f] = fc.Aim.Value; }

                // --- observations this tick
                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    if (o == null) continue;
                    EntityId champ;
                    if (freya.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                foreach (var e in t.Updated) { Live lu; if (live.TryGetValue(e, out lu) && lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e); }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // 1. OnTick for objects live before this tick
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                // 2. new objects: OnSpawn + OnTick
                foreach (var e in spawnedOwned)
                {
                    var type = cat.Get(e.TypeId); var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (ProjectileDef.IsProjectileFamily(type) && kitTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live);
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++; LastCauseType[ko.Id] = type;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts: melee hit lists (recorded seed), projectile flights + recorded hits, Electric Shield triggers
                foreach (var l in live.Values.ToList())
                {
                    if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                    if (l.O != null && MeleeDef.IsMelee(l.O.Type) && (t.Spawned.Contains(l.E) || t.Updated.Contains(l.E)))
                    {
                        if (l.MeleeSeen == null) l.MeleeSeen = new HashSet<EntityId>();
                        foreach (var tid in Hits(l.E))
                        {
                            if (!l.MeleeSeen.Add(tid)) continue;
                            var view = ctx.Views.FirstOrDefault(v => v.Id == tid);
                            if (view.Id != tid) continue;
                            if (!t.Spawned.Contains(l.E)) Measure(l.Type + " melee hit after spawn (ticks)", (t.Ms - l.O.SpawnMillis) / 34.0);
                            ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
                        }
                    }
                }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    if (l.P != null) ScoreFlight(l, rem, t, chars);
                    if (l.O == null || l.P == null) continue;
                    var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target");
                    if (tf != null)
                    {
                        var tid = ParseId(tf.Value.ToString()); var view = ctx.Views.FirstOrDefault(v => tid.HasValue && v.Id == tid.Value);
                        if (tid.HasValue && view.Id == tid.Value) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                    }
                }
                foreach (var e in t.Spawned)
                {
                    var rt = cat.Get(e.TypeId); var o = Ref(e, "Owner");
                    if (rt.Is("Ticks") && rt.Is("Buff") && rt.HasConst("Radius") && rt.Single("Damage") > 0 && o != null && Ref(e, "Target") == o && !freya.Contains(o.Value)) Pulses[e] = t.Number + 1;
                }
                foreach (var k in Pulses.Where(kv => kv.Value < t.Number).Select(kv => kv.Key).ToList()) Pulses.Remove(k);
                ShieldTriggers(ctx, t, live, removedBy, anyOwner, chars);
                // 4. post-move: OnMoved, then removals (post-move owner pose)
                ctx.PostMove = true;
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    if (l.O != null)
                    {
                        var rem = kv.Value.Record;
                        string why = rem.Fields.Any(f => f.Hash == WallPayload) ? "Wall" : rem.Fields.Any(f => f.Name == "Interrupted") ? "Interrupted" : rem.Fields.Any(f => f.Hash == ReplacedPayload) ? "Replaced"
                            : rem.Fields.Any(f => f.Name == "LastTick") ? "LastTick" : rem.Fields.Count == 0 ? "Expired" : "Other";
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, freya, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
            Out.WriteLine(rn + ": Ravener " + string.Join(",", freya) + " ticks " + ticks + " scripted objects " + objects);
            if (freya.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "ravener", freya.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    /// <summary>Host events for live Electric Shields: an enemy hit on the protected character (negated projectile: removal names the shield or
    /// targets the protected; enemy melee whose TargetsHit holds the protected) is reported as OnHit(attacker).</summary>
    static void ShieldTriggers(Ctx ctx, ReplayTick t, Dictionary<EntityState, Live> live, Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> anyOwner, Dictionary<EntityId, Char> chars)
    {
        foreach (var l in live.Values.ToList())
        {
            if (l.O == null || !(l.S is ElectricShieldScript)) continue;
            var prot = l.O.Target.IsNone ? l.O.Owner : l.O.Target;
            var attackers = new List<EntityId>();
            foreach (var kv in removedBy)
            {
                var e = kv.Key; var rt = ctx.Cat.Get(e.TypeId);
                if (!ProjectileDef.IsProjectileFamily(rt)) continue;
                bool names = kv.Value.Record.Fields.Any(f => { var id = ParseId(f.Value.ToString()); return id.HasValue && (id.Value == l.O.Id || id.Value == prot); });
                if (!names) continue;
                EntityId a; if (anyOwner.TryGetValue(Id(e), out a) && a != l.O.Owner) attackers.Add(a);
            }
            foreach (var e in t.Spawned.Concat(t.Updated))
            {
                var rt = ctx.Cat.Get(e.TypeId);
                if (!MeleeDef.IsMelee(rt) || !Hits(e).Contains(prot)) continue;
                EntityId a; if (anyOwner.TryGetValue(Id(e), out a) && a != l.O.Owner) attackers.Add(a);
            }
            // enemy dash interrupted against the protected (MoltenFist into the shield)
            foreach (var kv in removedBy)
            {
                var e = kv.Key; var rt = ctx.Cat.Get(e.TypeId);
                if (!rt.Is(DisplacementDef.DashId) || !kv.Value.Record.Fields.Any(f => f.Name == "Interrupted")) continue;
                EntityId a; Char ac, pc; if (!anyOwner.TryGetValue(Id(e), out a) || !chars.TryGetValue(a, out ac) || !chars.TryGetValue(prot, out pc) || !ac.HasPos || !pc.HasPos) continue;
                double gap = V2.Dist(CurrentPos(ac), CurrentPos(pc)); Measure("ElectricShield trigger: interrupted dash owner gap (m)", gap);
                if (gap <= DashTriggerGap) attackers.Add(a);
            }
            // enemy pulse buffs (Ticks + Radius + Damage on the caster, e.g. WhiplashAlternate): first pulse at spawn+1 (TickOnImpact)
            foreach (var pb in Pulses.ToList())
            {
                if (pb.Value != t.Number) continue;
                var e = pb.Key; var rt = ctx.Cat.Get(e.TypeId); var a = Ref(e, "Owner"); Char ac, pc;
                if (a == null || !chars.TryGetValue(a.Value, out ac) || !chars.TryGetValue(prot, out pc) || !ac.HasPos || !pc.HasPos) continue;
                if (V2.Dist(ac.Pos, pc.Pos) <= rt.Single("Radius") + pc.Radius) attackers.Add(a.Value);
            }
            foreach (var a in attackers.Distinct())
            {
                Char ac; if (!chars.TryGetValue(a, out ac) || ac.Team == l.O.Team) continue;
                var view = ctx.Views.FirstOrDefault(v => v.Id == a); if (view.Id != a) continue;
                ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
            }
        }
    }

    /// <summary>Host rule for the replay: an interrupted enemy dash counts as a negated hit when its owner ends within this gap of the protected.</summary>
    static double DashTriggerGap = 2.5;
    static bool UseSyncedAim = true;
    static readonly Dictionary<EntityState, int> Pulses = new Dictionary<EntityState, int>();
    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        if (p[0] == "UseSyncedAim") { UseSyncedAim = p.Length < 2 || p[1] == "1"; return; }
        var f = typeof(FreyaKit.Measured).GetField(p[0]);
        if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The KnockbackSpec a script used (base or variant of the causing object's type), matched by knockback type and range.</summary>
    static KnockbackSpec SpecFor(Dictionary<EntityState, Live> live, KitEffect ef, RetailCatalog cat)
    {
        RetailType src = null;
        foreach (var l in live.Values) if (l.O != null && l.O.Id == ef.Cause) { src = l.O.Type; break; }
        if (src == null) src = LastCauseType.ContainsKey(ef.Cause) ? LastCauseType[ef.Cause] : null;
        if (src == null) return null;
        foreach (var v in KnockbackRules.Variants(src)) if (v.Type != null && v.Type.Id == ef.TypeId && Math.Abs(v.Range - ef.Amount) < 1e-3) return v;
        var b = KnockbackRules.For(src); return b != null && b.Type != null && b.Type.Id == ef.TypeId ? b : null;
    }
    static readonly Dictionary<EntityId, RetailType> LastCauseType = new Dictionary<EntityId, RetailType>();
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
            var ad = Vec(e, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) c.Aim = V2.Norm(ad.Value); c.DmgStat = F(e, "Damage", c.DmgStat); c.Health = F(e, "Health", c.Health); c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.Dead = F(e, "IsDead", 0) != 0 || F(e, "Health", 1) <= 0; c.UnHitable = F(e, "IsUnHitable", 0) != 0;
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
        var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target"); var tid = tf != null ? ParseId(tf.Value.ToString()) : null;
        bool isChar = tid.HasValue && chars.ContainsKey(tid.Value);
        bool range = rem.Fields.Any(f => f.Hash == -1913042087);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : "other";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : pr.Kind == RemovalKind.RangeEnd);
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // ------------------------------------------------------------ comparison
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) { "Spring", "SpringExtended", "ShockVault", "ThunderClap", "RollingThunderClap", "ThunderSlam", "LightningStrikeLeap", "ElectricShield",
        "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> freya, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, FreyaData D, Dictionary<EntityState, Live> live)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }

        // enemy damage dealt this tick (shield consistency)
        foreach (var a in freya)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sh = F(c.E, "Shield", 0), hp = F(c.E, "Health", 0);
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Shield = sh; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, ds = sh - c.Shield;
            var mine = c.Pending.Concat(effects.Where(kv => kv.Value.Source == a || (kv.Value.Kind == KitEffectKind.Shield && kv.Value.Target == a))).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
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
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < StatTol, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe);
            }
            var shields = mine.Where(x => x.Value.Kind == KitEffectKind.Shield && x.Value.Target == a).ToList();
            if (shields.Count > 0)
            {
                double grant = shields.Sum(kv => kv.Value.Amount);
                double incoming = chars.Values.Where(x => x.Team != c.Team && !double.IsNaN(x.DmgStat)).Sum(x => Math.Max(0, F(x.E, "Damage", x.DmgStat) - x.DmgStat));
                string sk = shields.Select(kv => kv.Key).Distinct().Count() == 1 ? shields[0].Key : "(mixed)";
                bool exact = Math.Abs(ds - grant) < StatTol;
                if (incoming < 0.001) Check(sk, "shield", exact, "t" + t.Number + " dShield " + ds.ToString("0.##") + " predicted +" + grant);
                else Check(sk, "shield(under enemy damage)", exact || (ds < grant + 0.011 && grant - ds <= incoming + 0.011), "t" + t.Number + " dShield " + ds.ToString("0.##") + " predicted +" + grant + " enemy damage " + incoming.ToString("0.##"));
            }
            else if (ds > 0.5)
            {
                // a rise with an ElectricShieldSecondary spawn on Freya this tick that nobody predicted
                if (spawnedBuffs.Any(e => e.TypeId == D.ShieldBuff.Id && Ref(e, "Target") == a)) Check("(none predicted)", "shield", false, "t" + t.Number + " dShield " + ds.ToString("0.##"));
            }
            c.Damage = dmg; c.Energy = en; c.Shield = sh;
        }

        // buffs / knockbacks
        var used = new HashSet<EntityState>();
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Source) || !visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            { Char dc; if (chars.TryGetValue(ef.Target, out dc) && F(dc.E, "Health", 1) <= 0) { T.Add("(target killed by the hit)|" + kv.Key + " buff", true); continue; } }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.TypeId == D.Static.Id) Check(kv.Key, "staticStacks", Math.Abs(F(m, "Stacks", 1) - ef.Amount) < 0.5, "t" + t.Number + " recorded Stacks " + F(m, "Stacks", 1) + " predicted " + ef.Amount);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition"); Char tk;
                if (tp.HasValue && chars.TryGetValue(ef.Target, out tk))
                {
                    var p0 = CurrentPos(tk);
                    double err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount); Measure(kv.Key + " " + bname + (ef.Note != null ? "(" + ef.Note + ")" : "") + " TargetPosition error (m)", err);
                    if (ef.Note == "pull") { Char pc; if (chars.TryGetValue(owned.ContainsKey(ef.Cause) ? ef.Source : ef.Source, out pc)) { } Measure("ElectricShield pull |TP-P0| / gap", V2.Dist(tp.Value, p0) / Math.Max(0.01, ef.Amount / FreyaKit.Measured.PullFraction)); }
                    Measure(kv.Key + " " + bname + " |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    if (ef.Note != "pull")
                    {
                        var spec = SpecFor(live, ef, cat); var inp = Vec(tk.E, "InputDirection") ?? default(Vector2); float ms = (float)F(tk.E, "MovementSpeed", 0);
                        if (spec != null && V2.Len(inp) > 0.5f && KnockbackRules.UseInputInfluence) { var u = V2.Norm(inp); float k = spec.InputOffset(ms, ef.Amount, ef.Duration); err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount + u * k); }
                        Measure(kv.Key + " " + bname + " TargetPosition error with input influence (m)", err);
                    }
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " " + bname + " err " + err.ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || CastObjects.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn);
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // consumption: predicted RemoveBuff vs recorded removal; recorded consumptions (removal without payload before Duration) recall
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            bool rec = removedBy.Keys.Any(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec, "t" + t.Number + " predicted consume of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
        }
        foreach (var kv in removedBy)
        {
            var e = kv.Key; if (e.TypeId != D.SpringBuff.Id && e.TypeId != D.ShockVaultBuff.Id && e.TypeId != D.Static.Id) continue;
            EntityId champ; if (!owned.TryGetValue(Id(e), out champ)) continue;
            if (kv.Value.Record.Fields.Count != 0) continue;   // Duration / replaced / target died
            bool pred = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveBuff && x.Value.TypeId == e.TypeId && x.Value.Target == Ref(e, "Target"));
            Check("recall:consume " + e.TypeName, "explained", pred, "t" + t.Number + " recorded consumption of " + e.TypeName + " on " + Ref(e, "Target"));
        }
        // cooldown reductions are not on the wire; count them
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ReduceCooldown)) T.Add("(cooldown, not on the wire)|" + kv.Key + " " + kv.Value.Note, true);
    }

    /// <summary>Damage / Shield stats arrive at 0.1 precision: a x1.15 (PositiveCharge) amount can rise 0.1 off (13.7 for 13.8).</summary>
    const double StatTol = 0.101;
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"BashCombo","Strikes","script","melee hit list (Strikes); Damage 10 (+2 vs Static)+EnergyGain 5 (characters only); push along AimDirection; Spring/ShockVault empowerment (+BonusDamage, buff knockback 0.6/0.2, ShockVault GradualSlow+Static, consume); ElectricConduction shield 12; PositiveCharge x1.15","BashCombo"},
        new[]{"BashComboSecond","Strikes","script","same script (Damage 10)","BashComboSecond"},
        new[]{"BashComboThird","Strikes","script","same script (Damage 14, IsFinalComboStrike knockback 0.8/0.15 from data; Discharge vs Static unverified)","BashComboThird"},
        new[]{"Bash","Strikes","script","same script (Bash/BashSecond: no v410 casts; Arena uses BashCombo)","Bash"},
        new[]{"BashSecond","Strikes","script","same script (no v410 casts)","BashSecond"},
        new[]{"ChargedStrike","Strikes","script","AreaMelee hit list (Strikes); Damage 14; per enemy +ShieldAmount 14 (+ShieldAmountStatic 14 and Static consumed vs Static) in one ElectricShieldSecondary; Surge unverified","ChargedStrike"},
        new[]{"StormMace","Projectile","script","flight = Projectile; Damage 12+EnergyGain 6; Static target: consume, StormMaceKnockback 4.8/0.4 (KnockbackRules variant); else knockback 0.5/0.15 + Static; ThunderBolt/Tempest unverified","StormMace"},
        new[]{"StormMaceKnockback","Movement","script","KnockbackWallEffect motion = Movement; wall stop: Incapacitate WallCollisionBuffDuration 1.5 (+ThunderBolt)","StormMaceKnockback"},
        new[]{"ThunderClap","Movement","script","TravelBuff hop in place (Movement exception MaxRange 0); landing at Duration: Radius 2.5 Damage 10 (+6 vs Static)+EnergyGain 5, knockback 0.6/0.2, Static stacks; LightningRod shield 8/7/6 per hit","ThunderClap"},
        new[]{"ThunderSlam","Movement","script","EX: landing Radius 1 + line SlamRange 6.5 / SlamRadius 1: Damage 12 (+8 vs Static), GradualSlow 1.5, Static, knockback (2 casts, no target inside)","ThunderSlam"},
        new[]{"RollingThunderClap","Movement","script","RollingThunder rite variant (MaxRange 1.75); ThunderClap script (no v410 evidence)","RollingThunderClap"},
        new[]{"LightningStrikeLeap","Movement","script","ultimate TravelBuff (Movement); landing on removal tick: Radius 3 Damage 45 (+15 vs Static), knockback 1/0.2, Static stacks; Thunderstruck Stun 1 s","LightningStrikeLeap"},
        new[]{"Spring","Movement","script","TravelBuff leap = Movement; landing: SpringBuff (HasteDuration 1.5) on the owner","Spring"},
        new[]{"ShockVault","Movement","script","EX Spring: landing ShockVaultBuff (HasteDuration 2)","ShockVault"},
        new[]{"SpringExtended","Movement","script","ThunderingSpring variant (MaxRange 5.625, +BonusDuration); Spring script (no v410 evidence)","SpringExtended"},
        new[]{"SpringBuff","Effects","exception","haste ramp MaxHaste 0.9 decaying over HasteDuration (Effects fold); consumed by the Bash script (consume checks are on BashCombo rows)","recall:consume SpringBuff"},
        new[]{"ShockVaultBuff","Effects","exception","as SpringBuff (Duration 2); consumed by Bash with GradualSlow + Static on the target","recall:consume ShockVaultBuff"},
        new[]{"ElectricShield","Effects","script","Trance on the protected (Duration 1); first negated hit per attacker: ESS ShieldAmount[n-1] 18/15/12, EnergyGain 6, pull on the post-move gap (0.7 x gap, 0.045 + 0.09 x gap s), GradualSlow 2, Static stacks; HammerTime -5 s Thunderclap","ElectricShield"},
        new[]{"ElectricShieldSecondary","Effects","exception","shield buff; amount comes with the applier's Shield effect (ElectricShield/LightningRod/ElectricConduction/ChargedStrike); PositiveCharge read by the damage helper","recall:ElectricShieldSecondary"},
        new[]{"Static","Effects","script","debuff read by the appliers; Stacks mirror (re-application = live Stacks + 1); consumed by StormMace","recall:Static;recall:consume Static"},
        new[]{"ChainEffect","Effects","exception","BuffLink visual (LinkEffectEventSpell on the wire); no gameplay; never spawned in v410","ChainEffect"},
        new[]{"LightningSpeedBuff","Effects","exception","LightningSpeed rite: slot 1 -> BashComboLightningSpeedAbility for MaxHits 3 (cast pipeline swap); no v410 evidence","LightningSpeedBuff"},
        new[]{"TempestBuff","Effects","generic","Tempest rite haste (SpeedModifier 0.35, Effects fold); applied by the StormMace script; no v410 evidence","TempestBuff"},
    };
    static readonly string[][] RiteTable = {
        new[]{"ElectricConductionUpgrade","script","BashScript: consuming SpringBuff/ShockVaultBuff grants ESS + ElectricConductionShieldAmount 12 for 3 s","equipped"},
        new[]{"LightningRodUpgrade","script","ThunderClapScript: ESS + sum LightningRodShieldAmount[i] (8/7/6) per enemy hit","equipped"},
        new[]{"ThunderstruckUpgrade","script","LightningStrikeLeapScript: Stun (34) ThunderstruckDuration 1 s per hit","equipped"},
        new[]{"PositiveChargeUpgrade","script","FreyaData.Dmg: damage x (1 + BonusDamageFactor 0.15) while ESS lives on Freya","equipped"},
        new[]{"HammerTimeUpgrade","script","ElectricShieldScript: first trigger ReduceCooldown ThunderClapAbility by 5 s (not on the wire)","equipped"},
        new[]{"ThunderBoltUpgrade","script","StormMace +12 vs Static, wall Incapacitate +0.5 s","no v410 evidence"},
        new[]{"TempestUpgrade","script","StormMace hit grants TempestBuff","no v410 evidence"},
        new[]{"TwinHammersUpgrade","exception","ability charges (TwinHammersCharges, CooldownIncrease): cast pipeline, not a kit script","no v410 evidence"},
        new[]{"TorrentUpgrade","script","ThunderClap +TorrentBonusDamage 5","no v410 evidence"},
        new[]{"RollingThunderUpgrade","generic","ability swap ThunderClap -> RollingThunderClap (Rites engine NewAbilityType)","no v410 evidence"},
        new[]{"SurgeUpgrade","script","ChargedStrike +BonusShield/+BonusShieldStatic, SurgeEnergyReturn 25","no v410 evidence"},
        new[]{"DischargeUpgrade","script","BashComboThird +BonusDamage 6 vs Static","no v410 evidence"},
        new[]{"StaticHammersUpgrade","exception","Static duration extension (BonusDuration 1, MaxDuration 6) on Bash hits: needs a buff-duration-extend KitEffect (change request)","no v410 evidence"},
        new[]{"LightningSpeedUpgrade","script","SpringScript grants LightningSpeedBuff on landing","no v410 evidence"},
        new[]{"ThunderingSpringUpgrade","generic","ability swap Spring -> SpringExtended (Rites engine) + BonusDuration in SpringScript","no v410 evidence"},
        new[]{"OverchargeUpgrade","exception","ElectricShield expiry: Static + ESS 16 to allies within OverchargeRadius 8 (trigger rule unknown, not scripted)","no v410 evidence"},
    };

    static readonly List<string> Findings = new List<string> {
        "Freya's retail folder is Characters\\Ravener (champion type Ravener 1606711539); Characters\\Stormcaller is a different kit (ArcaneFire, ChaosGrip, Displace, ...). Only 261124-055058 has a Ravener (4 entities over the rounds; rites ElectricConduction, LightningRod, Thunderstruck, PositiveCharge, HammerTime).",
        "PositiveCharge: Freya's damage on characters is x1.15 (BonusDamageFactor) while her ElectricShieldSecondary lives (BashComboSecond 11.5 = 10 x 1.15, LightningStrike 69 = (45+15) x 1.15). Hits on non-character objects with Health (RiteOfBonesObject) deal plain Damage and give no EnergyGain. Damage/Shield stats are synced at 0.1 precision (13.7 for 13.8), scored with 0.101 tolerance.",
        "Static: Bash-family hits on a Static target deal Static.BonusDamage 2 more without consuming it (switch off: 96.55% vs 99.18%); ThunderClap (+6), LightningStrike (+15), ThunderSlam (+8) add their own BonusDamage. Re-application (ThunderClap, LightningStrike, ThunderSlam, Electric Shield) replaces the live Static (payload 236468642) with Stacks = live Stacks + 1 (staticStacks 54/54, up to 3 seen). Storm Mace and Charged Strike consume it (removal without payload).",
        "Storm Mace on Static: StormMaceKnockback 4.8 m / 0.4 s (KnockbackRules targetBuff:Static variant, KnockbackCanCastAbilitiesStatic False => full input influence); otherwise Knockback 0.5 / 0.15 + Static. With the KnockbackRules input offset (target's synced InputDirection / MovementSpeed) TargetPosition errors are 0.011 m (base) and 0.18 m (Static) median. StormMaceKnockback stopped by a wall (payload -659385717) applies Incapacitate 1.5 s on the removal tick.",
        "Charged Strike: per enemy hit +ShieldAmount 14, +ShieldAmountStatic 14 more for a Static target whose Static is consumed; one ElectricShieldSecondary carries the sum (2 targets both Static = 56; 2 targets one Static = 42).",
        "Bash empowerment: the owner's SpringBuff / ShockVaultBuff is consumed only by a swing that hits (switch off: 94.37%); it adds the buff's BonusDamage (6 / 12) and the buff's knockback 0.6 / 0.2 (not the *Consume 3 / 0.5 constants); ShockVaultBuff also applies GradualSlow 2 s + Static. ElectricConduction grants ElectricShieldSecondary + 12 shield for 3 s on every consumption. Melee knockbacks push along the champion's synced AimDirection (0.06-0.09 m median error vs 0.25-0.37 for owner->target).",
        "Thunderclap lands exactly when age >= Duration 0.4 s on the world clock (spawn+12 ticks; one-frame look-ahead: 85.9%); LightningRod adds 8/7/6 shield per enemy hit. The ultimate hits on its removal tick (PreWait 0.1 + Duration 0.3 + PostWait 0.6; at PreWait+Duration: 97.99%); Thunderstruck Stun 1 s.",
        "Electric Shield triggers on the first negated hit per attacker, the spawn tick included: negated projectiles (removal payload Negated + a reference to the shield), enemy melee hit lists, interrupted enemy dashes ending within 2.5 m (MoltenFist, 0.9 m median), pulse buffs (WhiplashAlternate, first pulse at spawn+1). Effects: ESS ShieldAmount[n-1] (18 first attacker), EnergyGain 6, GradualSlow 2 s, Static, and a pull sized on the post-move gap: distance 0.70 x gap (median 0.701), Duration 0.045 + 0.09 x gap (13/16 exact; dash attackers 0.02-0.03 s shorter). The retaliation also lands on a dashing (IsUnHitable) attacker.",
        "Release coverage: the 345 attributed v410 releases (261124-055058) are BashCombo 82, BashComboSecond 59, BashComboThird 46, ElectricShield 36, StormMace 36, ThunderClap 33, Spring 33, ChargedStrike 10, ShockVault 4, LightningStrikeLeap 4, ThunderSlam 2: every one is driven by a kit script in this gate (405 scripted objects incl. buffs). 260623-093850 is not on disk; the other v410 recordings have no Ravener.",
        "Spring / ShockVault landing grants SpringBuff 1.5 s / ShockVaultBuff 2 s on the removal tick (35/35).",
        "Hit inputs: melee hit lists are seeded from the recorded TargetsHit (Strikes gate: BashCombo 245/246, ChargedStrike 30/30), projectile hits from the recorded removal Target (flights scored by the Projectile component: 36/36). ArenaDummy has no synced position (area hits on dummies are not predicted). A killed target receives no knockback/debuff (host rule; 'target killed by the hit' rows).",
        "Residuals: ShockVault-empowered BashComboSecond/BashCombo and two BashComboThird hits on Thorn 650:3 (t18743-18760, stationary, damage applied) and 604:2 (t12045) produced no knockback/slow/Static (immunity state not identified); t861 Bash on a dummy was never sent to the recorder; 52 '(none predicted)' energy rises are warmup hits whose objects are not on the wire.",
        "Measured switches (kit table rate with the alternative): ClapLookAhead 85.9, UltimateHitsOnRemoval=0 97.99, BashStaticBonus=0 96.55, EmpowerConsumedOnlyOnHit=0 94.37, ChargedStrikeStaticShield=0 98.45, ShieldTriggerAppliesStatic=0 97.66, MeleePushAlongAim=0 98.64, PullFromPostMovePoses=0 98.37; defaults 99.18.",
    };
    static readonly string[] LibraryRequests = {
        "KitApi: KitBuffView should carry Stacks (Static stacking) so scripts need not mirror it through a Static script ledger.",
        "KitApi: a hook for negated hits on Trance buffs (ElectricShield), e.g. OnNegated(ctx, obj, attacker, sourceObject); the Freya kit uses OnHit(attacker) on the shield object.",
        "KitApi: KitEffect for extending a live buff's Duration (StaticHammers: Static +BonusDuration up to MaxDuration) and a documented removal-reason vocabulary for OnRemoved (\"Wall\", \"Replaced\", \"Interrupted\", \"Expired\", \"LastTick\").",
        "KitApi/ApplyBuff: Amount = Stacks for stacking buffs (host writes the synced Stacks state); Shield effects should name their buff (ESS) so the host removes the remaining shield with that buff.",
        "Movement/KnockbackRules: ElectricShield pull rule measured here (distance PullFraction x gap capped at KnockbackRange, Duration PullBase + PullPerMetre x gap) could replace the 'bespoke' note.",
        "Strikes/MatchSim: melee hit lists are host events; this gate seeds them from the recorded TargetsHit (Strikes gate verifies the lists separately). The host must report negated hits on Trance buffs from projectiles, melee, interrupted dashes and pulse buffs.",
        "IKitContext: expose the target's TypeId/template on CharacterView consistently (hosts must fill CharacterView.TypeId) - EnergyGain/PositiveCharge skip non-character objects (RiteOfBonesObject).",
        "Build: MatchSim loads every bin/DataHost.Kits.*.dll; a running MatchGate locks DataHost.Kits.Freya.dll and a rebuild during that window deletes it (csc CS2012). Builds should write to a temp name and move.",
        "Effects: PositiveCharge style damage factors (rite-gated, while a buff lives) as a modification of the owner's outgoing damage instead of per-script multiplication.",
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
            string status = n == 0 ? (row[2] == "script" ? "scripted, no v410 checks" : row[2] + ", no v410 checks") : 100.0 * p2 / n >= 95 ? row[2] == "script" ? "scripted, gated" : row[2] + ", gated" : row[2] == "script" ? "scripted, partial" : row[2] + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(26) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        var listed = new HashSet<string>(KitTable.Select(r => r[0]).Concat(RiteTable.Select(r => r[0])));
        var others = cat.Types.Where(x => x.Path != null && x.Path.StartsWith(FreyaData.Folder, StringComparison.Ordinal) && !listed.Contains(x.Name)).OrderBy(x => x.Name)
            .Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "Ravener" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : "unclassified" },
                { "note", x.Is("Ability") ? (x.Name == "ThunderClapAbility" ? "cast gate exception (cooldown gap, cast-pipeline.md R5); not a kit script" : "ability row: release timing/energy/cooldown by the Cast library (cast gate)") : "" } }).ToList();
        var rites = RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] }, { "evidence", r[3] } }).ToList();
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = FreyaKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(FreyaKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Freya kit scripts (dataserver/Kits/Freya; retail folder Characters\\Ravener) replay-seeded against every v410 recording with a Ravener. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; melee hit lists use the recorded TargetsHit." },
            { "summary", new Dictionary<string, object> { { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table }, { "riteTable", rites }, { "otherObjects", others }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes; '(cooldown, not on the wire)' counts HammerTime reductions (cooldowns are not synced). recall:* rows count recorded Freya-owned spawns / consumptions explained by a prediction on the same tick." } };
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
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
