// TayaGate.exe [gameRoot] [out.json|-] [--replays a,b] [--replays-dir <dir>[,<dir>]] [--variant name=value ...] [--data <v409 dir>] [--trace rec:from-to]
// 2026-11-30: reads every v409 AND v410 recording with the champion (v410 with the retail schema NetworkSchema.Default) plus any
// --replays-dir folder (e.g. a friend's recordings of the same matches: a recording of a match already counted replaces it only when its
// client played this champion, otherwise it is dropped; Kits/Tools/GateEvidence.cs). Report summary.byVersion = v409 / v410 / combined.
// Statements below that say "no v410 recording" predate this; the v410 evidence notes are in the report findings and dataserver/README.md.
// Replay-seeded gate for the Taya kit scripts (Kits/Taya/TayaKit.cs; retail folder Characters\Nomad, champion type Nomad 154382530) on the
// five v409 recordings with a Nomad (240403-051412 in ClientReplays; 260428-175134, 260430-125337, 260502-144920, 260505-192130 in
// Old\409\ClientReplays; ~630 releases). Taya has no v410 recording; v409 gameplay is identical to v410 (only 100 SharedSeason* types
// differ: Data host - v409 round trip.json), so the replays are decoded with the v409 schema (dataserver/data/v409) and the constants come
// from the v410 catalog.
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Taya-owned object a script drives (state
// seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like MatchSim would, and compares the emitted
// KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Taya vs her Damage stat rise (dummy targets: dummy Health drop)
//   energy   : predicted EnergyGain vs her Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted Heal on a target vs the target's Health rise this tick
//   buffs    : predicted ApplyBuff / Knockback (target, type) vs recorded Taya-owned buff spawns on that target this tick (+ Duration)
//   recall   : recorded Taya-owned buff spawns explained by a prediction on the same tick
//   landing  : Throw component (replay seed) landing tick vs the recorded WindBombThrow / CompanionCall removal
// Hit inputs (the host's component events): boomerangs (CurveProjectile / CurveProjectile2 motion is not modelled by the Projectile
// component), Wind Strike impacts and the Companion Call homing projectile = the recorded hit effect (Taya-owned EffectEventSpell whose
// Effect is the object type's HitEffect / HitEffectEmpowered / HitEffect2 / ImpactEffect, Target = the hit character), attributed to the
// live object of that type nearest the target (approximate curve position); Wind Bomb = Throw.Tick affected list on the landing tick.
// Direct hits on a countering target are negated by the host (no OnHit).
// Report: outputs/Data host - Taya kit gate.json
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
using DataHost.KitGates;
using DataHost.Kits.Taya;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class TayaGate
{
    static TextWriter Out;
    static readonly string[] V409 = { "240403-051412", "260428-175134", "260430-125337", "260502-144920", "260505-192130" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, DashStopPayload = 390104445;
    const string Champion = "Nomad";
    /// <summary>Effect constants that mark a character contact of the object type.</summary>
    static readonly string[] HitEffectNames = { "HitEffect", "HitEffectEmpowered", "HitEffect2", "ImpactEffect" };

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
    static string S(EntityState e, string f) { GameValue v; return e.TryGet(f, out v) ? v.ToString() : null; }
    static Vector2? Vec(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; var m = VecRx.Match(v.ToString()); if (!m.Success) return null; return new Vector2(float.Parse(m.Groups[1].Value, Inv), float.Parse(m.Groups[2].Value, Inv)); }
    static int TypeRef(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return 0; var m = NumRx.Match(v.ToString()); return m.Success ? int.Parse(m.Value) : 0; }
    static EntityId Id(EntityState e) { return new EntityId(e.Index, e.Generation); }

    // ------------------------------------------------------------ tallies
    sealed class Tally
    {
        public readonly SortedDictionary<string, int[]> C = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        public void Add(string k, bool pass) { GateEvidence.Record(k, pass); int[] c; if (!C.TryGetValue(k, out c)) C[k] = c = new int[2]; c[0]++; if (pass) c[1]++; }
        public object Json() { return C.ToDictionary(kv => kv.Key, kv => (object)new Dictionary<string, object> { { "n", kv.Value[0] }, { "pass", kv.Value[1] }, { "rate", Rate(kv.Value[1], kv.Value[0]) } }); }
    }
    static object Rate(int p, int n) { return n == 0 ? (object)null : Math.Round(100.0 * p / n, 2); }
    static readonly Tally T = new Tally();
    static string Rec = "";
    static readonly Dictionary<string, List<string>> Fails = new Dictionary<string, List<string>>();
    static void Check(string obj, string check, bool pass, string detail = null)
    {
        T.Add(obj + "|" + check, pass);
        if (!pass && detail != null) { detail = Rec + " " + detail; List<string> l; if (!Fails.TryGetValue(obj + "|" + check, out l)) Fails[obj + "|" + check] = l = new List<string>(); if (l.Count < 14) l.Add(detail); }
    }
    static readonly SortedDictionary<string, List<double>> Dist = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
    static void Measure(string k, double v) { List<double> l; if (!Dist.TryGetValue(k, out l)) Dist[k] = l = new List<double>(); l.Add(v); }
    static readonly SortedDictionary<string, int> Counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
    static void Count(string k) { int n; Counts.TryGetValue(k, out n); Counts[k] = n + 1; }

    // ------------------------------------------------------------ mirrors
    sealed class Char
    {
        public EntityState E; public EntityId Id; public int Team; public float Radius = 0.5f;
        public Vector2 Pos, PrevPos; public bool HasPos, HasPrev; public Vector2? Aim;
        public double Health = double.NaN, Energy, Damage; public bool HaveStats;
        /// <summary>Unsynced fraction of the predicted internal Energy (the Energy field arrives as a whole number).</summary>
        public double EFrac;
        public bool Dead, UnHitable;
        public List<KeyValuePair<string, KitEffect>> Pending = new List<KeyValuePair<string, KitEffect>>();
        public bool Visible { get { var m = E.Movement; return m != null && m.LastSnapshotHadPosition && m.IsInLineOfSight; } }
    }
    sealed class Ctx : IKitContext, IKitWorld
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
        public bool TryCharacter(EntityId id, out KitCharacterInfo info)
        {
            Char c; info = default(KitCharacterInfo); if (!Chars.TryGetValue(id, out c)) return false;
            info = new KitCharacterInfo { Id = id, TypeId = c.E.TypeId, Team = c.Team, Health = (float)F(c.E, "Health", 0), MaxHealth = (float)F(c.E, "MaxHealth", 0), MaxRecoveryHealth = (float)F(c.E, "MaxRecoveryHealth", 0), Shield = (float)F(c.E, "Shield", 0), Energy = (float)F(c.E, "Energy", 0), IsDead = c.Dead };
            return true;
        }
        public IEnumerable<KitObject> Objects(EntityId owner, EntityId target, int typeId) { return Enumerable.Empty<KitObject>(); }
        public bool TryObject(EntityId id, out KitObject obj) { obj = null; return false; }
        public bool IsCountering(EntityId target, EntityId attacker, int sourceType)
        {
            foreach (var b in BuffsOn(target))
            {
                string n = Name(Cat, b.TypeId);
                if (!CounterNames.Contains(n)) continue;
                if (n == "Parry" && !ParryNegatesBoomerangs && sourceType != 0) { RetailType st; if (Cat.TryGet(sourceType, out st) && (st.Is(ProjectileDef.CurveId) || st.Is(ProjectileDef.Curve2Id))) continue; }
                if (n != "DivineShieldBuff") return true;
                Char tc, ac; if (!Chars.TryGetValue(target, out tc) || !Chars.TryGetValue(attacker, out ac) || !tc.Aim.HasValue || !tc.HasPos || !ac.HasPos) return true;
                var to = ac.Pos - tc.Pos; if (V2.Len(to) < 1e-3f) return true;
                if (RetailGeometry.AngleDeg(tc.Aim.Value, to) <= 75f) return true;
            }
            return false;
        }
    }
    static readonly HashSet<string> CounterNames = new HashSet<string>(StringComparer.Ordinal) { "Parry", "DivineShieldBuff", "ArcaneBarrierBuff", "SkyStrikeCounter" };
    /// <summary>Parry (Swordmaster) negates boomerang contacts (measured off: recorded damage lands through Parry on 7/7).</summary>
    static bool ParryNegatesBoomerangs = false;
    /// <summary>Hit effects carry the boomerang Direction (out pass: the synced Direction; return pass: reversed); attribute by it, ties by the approximate curve position.</summary>
    static bool AttributeByDirection = true;
    /// <summary>Energy arrives as a whole number; fractional predicted gains (EnergyGain x 0.5^k) cannot be scored exactly. True = score the floor of a predicted internal energy (measured worse: no consistent floor/round shadow); false = fractional predictions pass within +-1 (own check name).</summary>
    static bool EnergyFloorWire = false;
    static double DirScore(Live x, Vector2 ed, Ctx ctx, Vector2 at)
    {
        var od = x.O.State.Vec("Direction"); if (V2.Len(od) < 1e-3f || V2.Len(ed) < 1e-3f) return 10 + V2.Dist(ApproxPos(ctx, x), at);
        double c = Math.Abs(V2.Dot(V2.Norm(od), V2.Norm(ed)));
        return (1 - c) * 100 + V2.Dist(ApproxPos(ctx, x), at) * 0.01;
    }
    static bool Negated(Ctx ctx, Live l, EntityId target)
    {
        if (l.O == null || !ctx.IsCountering(target, l.Owner, l.O.Type.Id)) return false;
        T.Add("(negated by a counter buff: no OnHit)|" + l.Type, true); Count("negated " + l.Type + " by " + string.Join("+", ctx.BuffsOn(target).Select(b => Name(ctx.Cat, b.TypeId)).Where(n => CounterNames.Contains(n)))); return true;
    }
    sealed class Live
    {
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Throw Th; public EntityId Owner;
        public Vector2 Start; public HashSet<string> HitEffects;
    }

    static KitEffect Marker(Live l) { return new KitEffect { Kind = (KitEffectKind)(-1), Cause = l.O != null ? l.O.Id : Id(l.E), Note = l.Type }; }

    /// <summary>Approximate boomerang position for attribution only: out from the spawn pose to TargetPosition until TurnPoint x LifeTime, then back
    /// to the owner's current pose; CurveProjectile2 adds a lateral bow CurveWidth x sin(pi u).</summary>
    static Vector2 ApproxPos(Ctx ctx, Live l)
    {
        var st = l.O.State; float life = st.Float("LifeTime"); if (life <= 0) life = 1;
        float age = (ctx.Now - l.O.SpawnMillis) / 1000f, u = Math.Min(1, age / life);
        float turn = l.O.Type.Single("TurnPoint", 0.5f); if (turn <= 0 || turn > 1) turn = 0.5f;
        Vector2 tgt = st.Vec("TargetPosition"), own; if (!ctx.TryPosition(l.Owner, out own)) own = l.Start;
        Vector2 p = u < turn ? l.Start + (tgt - l.Start) * (u / turn) : (turn >= 1 ? tgt : tgt + (own - tgt) * ((u - turn) / (1 - turn)));
        float cw = st.Float("CurveWidth"); if (cw != 0) { var dir = V2.Norm(tgt - l.Start); p = p + V2.Right(dir) * (cw * (float)Math.Sin(Math.PI * u)); }
        return p;
    }

    static int Run(string[] args, string root)
    {
        var replays = V409; GateEvidence.ParseArgs(args);
        string dataDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--replays") replays = args[i + 1].Split(','); if (args[i] == "--data") dataDir = args[i + 1];
            if (args[i] == "--trace") { var p = args[i + 1].Split(':', '-'); TraceRec = p[0] + "-" + p[1]; TraceFrom = int.Parse(p[2]); TraceTo = int.Parse(p[3]); }
        }
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--replays-dir" || args[i - 1] == "--variant" || args[i - 1] == "--data" || args[i - 1] == "--trace"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Taya kit gate.json");

        NetworkSchema schema;
        try { schema = NetworkSchema.LoadClient(dataDir, new NetworkSchemaOptions { GameplayVersion = 409 }); }
        catch (IOException ex)
        {
            Out.WriteLine("v409 data busy (" + ex.Message.Split('\n')[0].Trim() + "); loading a temp copy");
            string tmp = Path.Combine(Path.GetTempPath(), "tayagate-v409-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            CopyDir(dataDir, tmp);
            schema = NetworkSchema.LoadClient(tmp, new NetworkSchemaOptions { GameplayVersion = 409 });
        }
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        TayaKit.Install(cat);
        var D = TayaKit.Data;
        var replayInfo = new List<object>();
        var dirs = GateEvidence.BaseDirs(root);

        var baseFiles = new List<string>();
        foreach (var rn in replays)
        {
            var file = dirs.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*.clientreplay")).FirstOrDefault(x => Path.GetFileName(x).Contains(rn));
            if (file == null) { Out.WriteLine("missing " + rn); continue; }
            if (GateEvidence.MetaOf(file).Version == 409) baseFiles.Add(file);
        }
        var files = GateEvidence.Find(root, GateEvidence.ChampionId(cat, Champion), ReferenceEquals(replays, V409) ? null : replays, null, baseFiles);
        foreach (var file in files)
        {
            var rn = Path.GetFileNameWithoutExtension(file);
            GateEvidence.Version = GateEvidence.MetaOf(file).Version; var fschema = GateEvidence.Version == 410 ? NetworkSchema.Default : schema;
            var hdr = ReplayReader.ReadHeader(file); Rec = rn;
            MapGeometry map = null;
            try { map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12"); map.SetCollision(MapGeometry.SpawnBlock, false); } catch (Exception ex) { Out.WriteLine("map " + hdr.Map + ": " + ex.GetBaseException().Message); }
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, fschema).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, fschema);
            var chars = new Dictionary<EntityId, Char>(); var taya = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var lastCast = new Dictionary<EntityId, int>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            int ticks = 0, objects = 0, releases = 0;
            foreach (var t in w.Ticks())
            {
                ticks++;
                ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                foreach (var e in t.Spawned)
                    if (e.Has("Health") && e.Has("MaxHealth"))
                    {
                        RetailState rs; RetailType ct; cat.TryGet(e.TypeId, out ct);
                        var c = new Char { E = e, Id = Id(e), Radius = ct != null && ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                        if (e.TypeName == Champion) taya.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                if (taya.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                {
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !taya.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                    if (e.TypeName == Champion)
                    {
                        int n = (int)F(e, "AbilityCastCount", -1); int prev;
                        if (n >= 0) { if (lastCast.TryGetValue(Id(e), out prev) && n > prev) { releases++; Count("release " + Name(cat, TypeRef(e, "CastingAbilityType"))); } lastCast[Id(e)] = n; }
                    }
                }
                foreach (var f in taya) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue) ctx.Aim[f] = fc.Aim.Value; }

                // --- observations this tick
                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    if (o == null) continue;
                    EntityId champ;
                    if (taya.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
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
                    RetailType type; if (!cat.TryGet(e.TypeId, out type)) continue;
                    var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    Live l = null;
                    if (ThrowDef.IsThrow(type) && type.Path != null && type.Path.StartsWith(TayaData.Folder, StringComparison.Ordinal))
                    {
                        var st = Vec(e, "StartPosition"); var tp = Vec(e, "TargetPosition");
                        if (st.HasValue && tp.HasValue)
                        {
                            float? dur = e.Has("Duration") ? (float?)F(e, "Duration", 0) : null;
                            var th = Throw.FromSynced(ThrowDef.For(type), Id(e), champ, (int)F(e, "Team", 0), st.Value, tp.Value, dur, ctx.AimOf(champ) ?? new Vector2(1, 0), t.Ms);
                            live[e] = l = new Live { E = e, Type = type.Name, Th = th, Owner = champ };
                        }
                    }
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    if (l == null && !live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++;
                    Vector2 sp; l.Start = Vec(e, "StartPosition") ?? (ctx.TryPosition(champ, out sp) ? sp : default(Vector2));
                    l.HitEffects = new HashSet<string>(type.Consts.Values.Where(c => c.ValueType == "EffectAsset" && c.Value != null && HitEffectNames.Contains(c.Name)).Select(c => c.Value.ToString()).Where(g => g.Trim('0').Length > 0));
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts: throw landings (Throw component), recorded hit effects
                foreach (var l in live.Values.ToList())
                {
                    if (l.Th == null || l.Th.Removed) continue;
                    var land = l.Th.Tick(ctx);
                    if (land == null || l.O == null) continue;
                    foreach (var h in land.Affected)
                    {
                        var view = ctx.Views.FirstOrDefault(v => v.Id == h.Target); if (view.Id != h.Target) continue;
                        if (view.Team != l.O.Team && Negated(ctx, l, view.Id)) continue;
                        ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, land.Target);
                    }
                }
                foreach (var e in spawnedOwned)
                {
                    if (e.TypeName != "EffectEventSpell") continue;
                    var tg = Ref(e, "Target"); EntityId ch; Char tc; string g = S(e, "Effect");
                    if (tg == null || g == null || !owned.TryGetValue(Id(e), out ch) || tg.Value == ch || !chars.TryGetValue(tg.Value, out tc)) continue;
                    var cands = live.Values.Where(x => x.O != null && x.Owner == ch && x.HitEffects != null && x.HitEffects.Contains(g)).ToList();
                    if (cands.Count == 0) { Count("hit effect without a live scripted object: " + g); continue; }
                    var view = ctx.Views.FirstOrDefault(v => v.Id == tg.Value); if (view.Id != tg.Value) continue;
                    Live best = cands[0];
                    if (cands.Count > 1)
                    {
                        Count("hit effect attribution: " + cands.Count + " live candidates (" + best.Type + ")");
                        best = AttributeByDirection && Vec(e, "Direction").HasValue ? cands.OrderBy(x => DirScore(x, Vec(e, "Direction").Value, ctx, view.Position)).First()
                            : cands.OrderBy(x => x.O.Type.Is(ProjectileDef.CurveId) || x.O.Type.Is(ProjectileDef.Curve2Id) ? V2.Dist(ApproxPos(ctx, x), view.Position) : 0).First();
                    }
                    Measure(best.Type + " hit: age at contact (ticks)", (t.Ms - best.O.SpawnMillis) / 34.0);
                    if (view.Team != best.O.Team && Negated(ctx, best, view.Id)) continue;
                    ctx.Effects.Add(Marker(best)); best.S.OnHit(ctx, best.O, view, view.Position);
                }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l) || l.Th == null) continue;
                    var pr = l.Th.Landing;
                    Check(l.Type, "landing:tick", pr != null && pr.Millis == t.Ms, "t" + t.Number + " recorded removal; predicted landing " + (pr == null ? "none" : (pr.Millis - t.Ms) + " ms off"));
                }
                // 4. post-move: OnMoved, then removals (post-move owner pose)
                ctx.PostMove = true;
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    if (l.O != null)
                    {
                        var rem = kv.Value.Record;
                        string why = rem.Fields.Any(f => f.Hash == WallPayload) ? KitRemoveReason.Wall : rem.Fields.Any(f => f.Name == "Interrupted") ? KitRemoveReason.Interrupted
                            : rem.Fields.Any(f => f.Hash == ReplacedPayload) ? KitRemoveReason.Replaced : rem.Fields.Any(f => f.Name == "LastTick") ? KitRemoveReason.LastTick
                            : rem.Fields.Any(f => f.Name == "Duration") ? KitRemoveReason.Duration : rem.Fields.Any(f => f.Hash == DashStopPayload) ? KitRemoveReason.Wall
                            : rem.Fields.Count == 0 ? KitRemoveReason.Expired : KitRemoveReason.Removed;
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                if (TraceRec == rn && t.Number >= TraceFrom && t.Number <= TraceTo) Trace(ctx, t, taya, chars, spawnedOwned, removedBy, owned, cat);
                Compare(ctx, t, taya, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D);
                // 6. mirrors
                foreach (var r in t.Removed)
                {
                    if (r.Final == null) continue; KitBuffView bv;
                    if (buffEnt.TryGetValue(r.Final, out bv)) { buffEnt.Remove(r.Final); List<KitBuffView> lst; if (buffs.TryGetValue(bv.Target, out lst)) lst.RemoveAll(x => x.Id == bv.Id); }
                }
                foreach (var e in t.Spawned)
                {
                    var tg = Ref(e, "Target"); if (tg == null || e.TypeName == "EffectEventSpell") continue;
                    var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0), Stacks = Math.Max(1, (int)F(e, "Stacks", 1)) };
                    buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                }
                Advance(chars, t);
            }
            Out.WriteLine(rn + ": Nomad " + string.Join(",", taya) + " ticks " + ticks + " releases " + releases + " scripted objects " + objects);
            if (taya.Count > 0) GateEvidence.Used(file, GateEvidence.Version);
            if (taya.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "gameplayVersion", hdr.GameplayVersion }, { "map", hdr.Map }, { "nomad", taya.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "releases", releases }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => Name(cat, x)).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    // --trace <replay>:<fromTick>-<toTick>: per-tick research timeline (stat deltas, owned spawns/removals, predictions).
    static string TraceRec; static int TraceFrom, TraceTo;
    static void Trace(Ctx ctx, ReplayTick t, HashSet<EntityId> taya, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat)
    {
        var sb = new StringBuilder("T" + t.Number + " ms" + t.Ms);
        foreach (var a in taya) { Char c; if (!chars.TryGetValue(a, out c)) continue; double dd = F(c.E, "Damage", 0) - c.Damage, de = F(c.E, "Energy", 0) - c.Energy; if (Math.Abs(dd) > 1e-3 || Math.Abs(de) > 1e-3) sb.Append(" [" + a + " dDmg " + dd.ToString("0.##") + " dEn " + de.ToString("0.##") + "]"); }
        foreach (var c in chars.Values) { if (double.IsNaN(c.Health)) continue; double dh = F(c.E, "Health", c.Health) - c.Health; if (Math.Abs(dh) > 1e-3) sb.Append(" hp" + c.Id + (taya.Contains(c.Id) ? "*" : "") + ":" + c.E.TypeName + "/T" + c.Team + "=" + dh.ToString("0.##")); }
        foreach (var e in spawnedOwned) sb.Append(" +" + e.TypeName + Id(e) + (Vec(e, "Direction").HasValue && e.TypeName != "EffectEventSpell" ? "{d" + Vec(e, "Direction").Value.X.ToString("0.00") + "," + Vec(e, "Direction").Value.Y.ToString("0.00") + "}" : "") + (Ref(e, "Target") != null ? "->" + Ref(e, "Target") : "") + (e.TypeName == "EffectEventSpell" ? "[" + EffName(cat, S(e, "Effect")) + " d" + (Vec(e, "Direction").HasValue ? Vec(e, "Direction").Value.X.ToString("0.00") + "," + Vec(e, "Direction").Value.Y.ToString("0.00") : "-") + "]" : e.Has("Duration") ? "(" + F(e, "Duration", 0).ToString("0.##") + ")" : ""));
        foreach (var kv in removedBy) { EntityId ch; if (owned.TryGetValue(Id(kv.Key), out ch) && kv.Key.TypeName != "EffectEventSpell") sb.Append(" -" + kv.Key.TypeName + Id(kv.Key) + "(" + string.Join(",", kv.Value.Record.Fields.Select(f => f.Name ?? f.Hash.ToString())) + ")"); }
        string cause = "?"; foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } sb.Append(" P:" + cause + ":" + e.Kind + (e.TypeId != 0 ? ":" + Name(cat, e.TypeId) : "") + (e.Amount != 0 ? ":" + e.Amount : "") + "->" + e.Target); }
        foreach (var a in taya) { Char c; if (chars.TryGetValue(a, out c) && c.HasPos) { sb.Append(" pos" + a + "=" + c.Pos.X.ToString("0.00") + "," + c.Pos.Y.ToString("0.00")); foreach (var o in chars.Values) if (o.Team != c.Team && o.HasPos) sb.Append(" d" + o.Id + "=" + V2.Dist(o.Pos, c.Pos).ToString("0.00") + (o.Visible ? "" : "H")); } }
        Out.WriteLine(sb.ToString());
    }
    static Dictionary<string, string> effNames;
    static string EffName(RetailCatalog cat, string g)
    {
        if (g == null) return "?";
        if (effNames == null)
        {
            effNames = new Dictionary<string, string>();
            foreach (var ty in cat.Types.Where(x => x.Path != null && x.Path.StartsWith(TayaData.Folder, StringComparison.Ordinal)))
                foreach (var c in ty.Consts.Values) if (c.ValueType == "EffectAsset" && c.Value != null && c.Owner == ty) { var k = c.Value.ToString(); if (!effNames.ContainsKey(k)) effNames[k] = ty.Name + "." + c.Name; }
        }
        string n; return effNames.TryGetValue(g, out n) ? n : g.Substring(0, 6);
    }

    static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src)) for (int i = 0; ; i++) { try { using (var a = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var b = File.Create(Path.Combine(dst, Path.GetFileName(f)))) a.CopyTo(b); break; } catch (IOException) { if (i > 50) throw; System.Threading.Thread.Sleep(200); } }
        foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        if (p[0] == "ParryNegatesBoomerangs") { ParryNegatesBoomerangs = p[1] == "1"; return; }
        if (p[0] == "AttributeByDirection") { AttributeByDirection = p[1] == "1"; return; }
        if (p[0] == "KnockbackPullClamp") { KnockbackPullClamp = p[1] == "1"; return; }
        if (p[0] == "EnergyFloorWire") { EnergyFloorWire = p[1] == "1"; return; }
        var f = typeof(TayaKit.Measured).GetField(p[0]);
        if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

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
            var ad = Vec(e, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) c.Aim = V2.Norm(ad.Value); c.Health = F(e, "Health", c.Health); c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.Dead = F(e, "IsDead", 0) != 0 || F(e, "Health", 1) <= 0; c.UnHitable = F(e, "IsUnHitable", 0) != 0;
        }
    }

    // ------------------------------------------------------------ comparison
    /// <summary>Taya-owned spawns that no kit script predicts by design (cast pipeline / generic objects).</summary>
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) { "HasteBuff", "WindStrike", "TornadoBuff", "Zephyr", "RecastBuff", "MountBuff", "SpawnSummonBuff",
        "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> taya, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, TayaData D)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };

        foreach (var a in taya)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0);
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy;
            var mine = c.Pending.Concat(effects.Where(kv => kv.Value.Source == a)).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.E.TypeName.Contains("Dummy"); };
            foreach (var g in mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target)).GroupBy(kv => kv.Value.Target))
            {
                Char dc = chars[g.Key]; double drop = dc.Health - F(dc.E, "Health", dc.Health); double want = g.Sum(kv => kv.Value.Amount);
                var causes = g.Select(kv => kv.Key).Distinct().ToList();
                if (double.IsNaN(drop)) continue;
                if (dc.E.TypeName.Contains("Invinci")) { T.Add("(invincible dummy: no health drop)|" + (causes.Count == 1 ? causes[0] : "(mixed)"), true); continue; }
                Check(causes.Count == 1 ? causes[0] : "(mixed)", "damage(dummy health)", Math.Abs(drop - want) < 0.11 || (drop > 0 && F(dc.E, "Health", 1) <= 0.01), "t" + t.Number + " dummy " + g.Key + " drop " + drop + " predicted " + want);
            }
            mine = mine.Where(kv => !(kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target))).ToList();
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Sum(kv => kv.Value.Amount);
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < StatTol, "t" + t.Number + " " + a + " en" + c.Energy + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount + "->" + kv.Value.Target + ":" + TName(chars, kv.Value.Target) + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? (dd < 0.001 ? "(none predicted, no damage)" : "(none predicted)") : ec.Count == 1 ? ec[0] : "(mixed)";
                double want = pe;
                if (EnergyFloorWire) { double inner = c.Energy + c.EFrac + pe; want = Math.Floor(inner + 1e-6) - c.Energy; }
                bool ok = Math.Abs(de - want) < 0.01;
                if (EnergyFloorWire) c.EFrac = ok ? (c.Energy + c.EFrac + pe) - Math.Floor(c.Energy + c.EFrac + pe + 1e-6) : 0;
                bool frac = Math.Abs(pe - Math.Round(pe)) > 1e-3;
                if (!EnergyFloorWire && frac) ok = Math.Abs(de - pe) <= 1.0;
                Check(ek, frac && !EnergyFloorWire ? "energy(fractional, wire +-1)" : "energy", ok, "t" + t.Number + " " + a + " en" + c.Energy + "/" + F(c.E, "MaxEnergy", -1) + " dEnergy " + de.ToString("0.##") + " predicted " + pe + " (wire " + want + ") dDamage " + dd.ToString("0.#"));
            }
            c.Damage = dmg; c.Energy = en;
        }

        // heals: target Health rise this tick vs predicted heal
        foreach (var g in effects.Where(kv => kv.Value.Kind == KitEffectKind.Heal).GroupBy(kv => kv.Value.Target))
        {
            Char tc; if (!chars.TryGetValue(g.Key, out tc) || double.IsNaN(tc.Health)) continue;
            if (!t.Updated.Contains(tc.E) && !t.Spawned.Contains(tc.E)) { T.Add("(heal target not updated this tick)|" + g.First().Key, true); continue; }
            double rise = F(tc.E, "Health", tc.Health) - tc.Health, want = g.Sum(kv => kv.Value.Amount);
            double room = Math.Min(F(tc.E, "MaxHealth", 1e9), F(tc.E, "MaxRecoveryHealth", 1e9)) - tc.Health;
            var causes = g.Select(kv => kv.Key).Distinct().ToList(); string hk = causes.Count == 1 ? causes[0] : "(mixed)";
            if (room < want - 0.11) { T.Add("(heal capped by MaxHealth)|" + hk, true); continue; }
            Measure(hk + " heal: Health rise - predicted", rise - want);
            Check(hk, "heal", Math.Abs(rise - want) < 0.11, "t" + t.Number + " " + g.Key + " Health rise " + rise.ToString("0.##") + " predicted " + want + " [" + string.Join(",", g.Select(kv => kv.Value.Note)) + "]");
        }

        // buffs
        var used = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            { Char dc; if (chars.TryGetValue(ef.Target, out dc) && F(dc.E, "Health", 1) <= 0) { T.Add("(target killed by the hit)|" + kv.Key + " buff", true); continue; } }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            if (ef.Note != null && ef.Note.StartsWith("Tailwind d")) { var dm = Regex.Match(ef.Note, @"d([0-9.]+)"); Char tc2; chars.TryGetValue(ef.Target, out tc2); Measure("Tailwind ally distance " + (m != null ? "applied" : "not applied"), double.Parse(dm.Groups[1].Value, Inv)); }
            Check(kv.Key, "buff:" + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Where(e => e.TypeName != "EffectEventSpell").Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.Knockback) { var tp = Vec(m, "TargetPosition"); if (tp.HasValue) { Measure(kv.Key + " knockback TargetPosition error, pre-move estimate (m)", V2.Dist(tp.Value, ef.Position)); KnockbackPost(kv.Key, ef, tp.Value, chars, t); } }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || CastObjects.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType");
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + Name(cat, ab) + " dur " + F(e, "Duration", -1));
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            bool rec = removedBy.Keys.Any(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec, "t" + t.Number + " predicted consume of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
        }
    }

    /// <summary>Damage stats arrive at 0.1 precision.</summary>
    const double StatTol = 0.101;
    static string TName(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName + (c.UnHitable ? "(U)" : "") + "/T" + c.Team : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    /// <summary>Knockback TargetPosition rule, scored from the target's post-move pose on the spawn tick (movement spec 6.1: the host takes P0
    /// post-move). Pull (Wind Bomb, Position = landing point): P0 + unit(Position - P0) x min(Amount, distance) (KnockbackPullClamp) or x Amount;
    /// push (Wind Strike / Companion Call): P0 + Direction x Amount.</summary>
    static bool KnockbackPullClamp = true;
    static void KnockbackPost(string cause, KitEffect ef, Vector2 rec, Dictionary<EntityId, Char> chars, ReplayTick t)
    {
        Char c; if (!chars.TryGetValue(ef.Target, out c)) return;
        var p0 = c.E.Movement != null && c.E.Movement.HasPosition ? c.E.Movement.Position : c.Pos;
        Vector2 pred;
        if (ef.Note == "WindBombPull")
        {
            var to = ef.Position - p0; float dist = V2.Len(to); var u = dist > 1e-4f ? to / dist : ef.Direction;
            pred = p0 + u * (KnockbackPullClamp ? Math.Min(ef.Amount, dist) : ef.Amount);
            Measure(cause + " knockback post-move: P0 + unit x Amount error (m)", V2.Dist(rec, p0 + u * ef.Amount));
            Measure(cause + " knockback post-move: landing point error (m)", V2.Dist(rec, ef.Position));
        }
        else pred = p0 + V2.Norm(ef.Direction) * ef.Amount;
        float err = V2.Dist(rec, pred);
        Measure(cause + " knockback TargetPosition error, post-move rule (m)", err);
        Check(cause, "knockback:targetPosition(post-move P0, <=0.15 m)", err <= 0.15f, "t" + t.Number + " recorded " + rec + " predicted " + pred + " P0 " + p0);
    }
    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"RazorBoomerang","Projectile","script","CurveProjectile (host contacts; flight not modelled by the Projectile component); per enemy hit Damage 14 x 0.5^k and EnergyGain 6 x 0.5^k (k = earlier hits of this boomerang, any target), damage rounded (Mathf.Round: 3.5 -> 4); RazorBoomerangCooldownBuff 0.9 s on Taya at the throw","RazorBoomerang"},
        new[]{"RazorBoomerangHaste","Projectile","script","same script (Haste slot swap and the ultimate's RazorBoomerangHasteUltimateAbility); Cold Wind: GradualSlow 0.4 s per enemy character hit; Tracking: +2 on the unreduced hit while the ultimate buff lives (ExtendBuff +0.8 s emitted, not scored)","RazorBoomerangHaste"},
        new[]{"XStrikeBoomerangLeft","Projectile","script","CurveProjectile2 (host contacts); Damage 12 x 0.5^k, EnergyGain 4 per hit; first early hit of the cast on a target (age <= LifeTime/2): Stun 0.5 (+Heavy Boomerangs 0.2) + XStrikeHitBuff 0.1; the other boomerang inside that 0.1 s: +BonusDamage 6","XStrikeBoomerangLeft"},
        new[]{"XStrikeBoomerangRight","Projectile","script","same script","XStrikeBoomerangRight"},
        new[]{"SpinningBoomerang","Projectile","script","EX X-Strike: Damage 16 + Stun 0.7 out; SpinningBoomerangReturn DamageReturn 24 (1 v409 cast)","SpinningBoomerang;SpinningBoomerangReturn"},
        new[]{"WindBombThrow","Strikes","script","Throw landing (Strikes Throw, 52/52 landing ticks); enemy character: pull Knockback (type 39, 1 m / 0.25 s) toward the landing point; no GradualSlow on the wire (BuffType/SlowDuration unused)","WindBombThrow"},
        new[]{"WindBombWindStreamArea","Effects","script","Wind Stream area: allies (Taya included) inside RadiusApply 2 (+ body radius) get HasteBuffLesser 1.2 s once per ally, from the tick after the spawn","WindBombWindStreamArea"},
        new[]{"HasteBuff","Effects","script","cast object (Effects haste + slot swap to RazorBoomerangHasteAbility); Tailwind: Haste 2.2 s on allies (not Taya) within TailwindRadius 4","HasteBuff"},
        new[]{"WindStrike","Effects","script","impact contacts at spawn (ImpactEffect): Damage 10 + EnergyGain 5 + Knockback 4.5 / 0.4 away from Taya","WindStrike"},
        new[]{"CompanionCallHomingProjectile","Projectile","script","ultimate: homing contacts Damage 30 + Knockback 1.8 / 0.3; removal mounts Taya (CompanionCallMountBuff + CompanionCallMountShieldBuff 5 s)","CompanionCallHomingProjectile"},
        new[]{"CompanionCall","Strikes","generic","Throw (Strikes) that spawns the homing projectile at the target point","CompanionCall|landing"},
        new[]{"RazorBoomerangCooldownBuff","Effects","script","applied by the boomerang script at the throw (Duration 0.9 measured; no Duration constant)","recall:RazorBoomerangCooldownBuff"},
        new[]{"XStrikeHitBuff","Effects","script","mark + Stun from the X-Strike script","recall:XStrikeHitBuff;recall:Stun"},
        new[]{"GradualSlow","Effects","generic","Cold Wind slow (Effects fold); Wind Bomb pull knockbacks; Cyclone wall effect","recall:GradualSlow;recall:Knockback;recall:KnockbackWallEffect"},
        new[]{"Haste","Effects","generic","Tailwind / Wind Stream hastes","recall:Haste;recall:HasteBuffLesser"},
        new[]{"CompanionCallMountBuff","Effects","script","mount + shield from the homing projectile removal","recall:CompanionCallMountBuff;recall:CompanionCallMountShieldBuff"},
    };
    static readonly List<string> Findings = new List<string> {
        "Taya's retail folder is Characters\\Nomad (champion type Nomad 154382530 = ledger Taya id). No v410 recording has a Nomad; the five v409 recordings (240403-051412 with 3 Nomad entities / 444 releases; 260428-175134, 260430-125337, 260502-144920, 260505-192130 in Old\\409 with 189) decode with dataserver/data/v409 and are scored against the v410 catalog constants.",
        "Boomerang contacts are on the wire as Taya-owned EffectEventSpell events whose Effect is the object type's HitEffect (RazorBoomerang 6e7291.., RazorBoomerangHaste HitEffectEmpowered 1bf7d6.., X-Strike / SpinningBoomerang 47e029.., CompanionCallHomingProjectile a0cc43.., WindStrike / Zephyr ImpactEffect 373204..), Target = the hit character. Their Direction is the boomerang's synced Direction on the out pass and reversed on the return pass or after a wall reflection (Target = Taya, WallImpact), so it picks the right boomerang when two are live (95.8% -> 96.6%).",
        "Razor Boomerang damage falls per hit of the same boomerang on any target: 14, 7, 3.5, 1.75 (x (1 - DamageReduction 0.5)^k), rounded with Mathf.Round (3.5 -> 4, 1.75 -> 2); EnergyGain 6 x (1 - EnergyReduction 0.5)^k. Per-target repeat reduction scores 87.0%, a single halving 90.5%. Razor Boomerang 100% (756 checks).",
        "X-Strike: Damage 12 x 0.5^k per hit of the same boomerang (no EnergyReduction constant: EnergyGain 4 every hit). The first hit of the cast on a target while the boomerang's age <= LifeTime/2 stuns (StunDuration 0.5; Heavy Boomerangs BaseBonusDuration +0.2 = 0.7) and applies XStrikeHitBuff 0.1 s (StunEffect event); later or late hits never stun. The other boomerang hitting inside the 0.1 s mark deals XStrikeHitBuff.BonusDamage 6 more (12 + 12 + 6 = 30 on one tick).",
        "Tracking (ultimate rite): boomerang hits deal +2 while CompanionCallMountShieldBuff lives, only on the unreduced (first) hit; MaxHits 5 is not a cap on the bonus. The shield buff spawns with Duration 5 (13/13); its lifetime reaches 9 s, consistent with +0.8 s per hit (ExtendBuff emitted, not scored here).",
        "RazorBoomerangCooldownBuff (Taya, Duration 0.9 for both boomerang variants, no Duration constant) spawns on every throw: 379/379.",
        "Wind Bomb: Strikes Throw lands on the recorded tick 52/52; enemy characters get a Knockback (type 39, KnockbackDuration 0.25) pulling them toward the landing point; the throw's BuffType GradualSlow / SlowDuration 1.5 never appears on the wire (switch on: 96.0%). Every landing spawns WindBombWindStreamArea; allies inside RadiusApply 2 (+ body radius) get HasteBuffLesser 1.2 s from the tick after its spawn.",
        "Cold Wind: Razor Boomerang Haste (and ultimate) enemy character hits apply GradualSlow 0.4 s (68/71); plain Razor Boomerang hits never do.",
        "Wind Strike: the buff's impact lands at spawn (age 0): Damage 10 + EnergyGain 5 per enemy (8/8 damage, 7/7 energy), Knockback 4.5 / 0.4 (type and Duration 6/6).",
        "Companion Call: CompanionCall throw lands on the recorded tick 13/13 and the homing projectile hits Damage 30 (dummy Health 10/10, champion 1/1); its removal mounts Taya (CompanionCallMountBuff + CompanionCallMountShieldBuff 5 s: 13/13 each).",
        "Parry (Swordmaster) does not negate boomerang contacts: 7/7 recorded hits through Parry deal damage. ArenaRangeDummy / ArenaWalkingDummy / ArenaInvinciDummy targets do not raise Taya's Damage stat: scored on the dummy's Health drop (invincible dummy excluded).",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Components/Projectile: CurveProjectile / CurveProjectile2 motion (TargetPosition out, back to CurveTarget = owner; RangeCurve, WidthCurve, TurnPoint, CurveWidth lateral bow; BreaksOnMapCollision=false wall reflection with UseReflectionVector; DestroyOnReturnCollision) and contact events once per pass per target. Today the template bounds only the lifetime; Taya's whole kit (and Jumong's SeekersArrowOrb, Ulric's AegisOfValor) needs it.",
        "Host contract / KitApi (additive): a hit 'pass' or travel direction on OnHit for curve projectiles (out / return / reflected) would let scripts tell the passes apart; Taya's rules only need the per-object hit count, which scripts keep themselves.",
        "Effects/Damage: hit damage is rounded with Mathf.Round after multiplicative reductions (Taya 3.5 -> 4, 1.75 -> 2); DamageResolver should round the same way (the kit rounds its own amounts today).",
        "Vitals: the champion Energy field is synced as a whole number while internal energy keeps fractions (EnergyGain x 0.5^k); hosts must keep the float internally and only quantize on the wire.",
        "Movement/KnockbackRules: Wind Bomb pull TargetPosition (KnockbackRange 1, KnockbackMinDistance 0.2 toward the landing point) and Wind Strike push (KnockbackRange 4.5 away from Taya) do not match P0 + dir x range from the post-move pose (0.5 m / 1.4 m median); a rule per source type is needed. Cyclone needs a knockback wall-hit event (KnockbackWallEffect + Stun).",
        "Gate host: Parry should not be in the generic counter list for projectile / curve contacts (Bakko-gate list); the IsCountering rule needs the source family.",
        "Net/NetworkSchema.LoadNames: same FileShare request as the Croak gate (two gates loading data/v409 at once fall back to a temp copy).",
    };
    static readonly string[][] RiteTable = {
        new[]{"ColdWindUpgrade","script","Razor Boomerang (Haste / ultimate variant only) enemy character hit: GradualSlow ColdWindDuration 0.4","equipped (240403): 68/71 predicted; 3 recorded slows on unattributed hits"},
        new[]{"TrackingUpgrade","script","+BonusDamage 2 on the unreduced boomerang hit while CompanionCallMountShieldBuff lives (MaxHits 5 is not a cap on the bonus: switch off measured better); each bonus hit emits ExtendBuff +TrackingDurationIncrease 0.8 on the ultimate buff (shield lifetimes up to 9 s); the spawn Duration stays 5","equipped (all three rite sets)"},
        new[]{"TailwindUpgrade","script","Haste cast: Haste TailwindDuration 2.2 on allies within TailwindRadius 4 (11 false positives at 2.5-4.5 m: a further condition is unknown)","equipped (240403)"},
        new[]{"HeavyBoomerangsUpgrade","script","X-Strike stun + BaseBonusDuration 0.2 (0.7 s); IntersectBonusDuration not observed","equipped (260428, 260502)"},
        new[]{"GaleUpgrade","exception","Haste cast spawns WindStrikeGale (projectile-slowing area, cast pipeline); its projectile slow is not scripted","equipped (240403)"},
        new[]{"CycloneUpgrade","exception","Wind Strike knockback into a wall: KnockbackWallEffect + Stun CycloneDuration 0.8 (needs a knockback wall event; 1 v409 case)","equipped (260428, 260502)"},
        new[]{"VortexUpgrade","exception","Wind Bomb spawns VortexArea (PullForce 1.4, Radius 2.2): pull area not scripted","equipped (260428, 260502)"},
        new[]{"BreathOfAirUpgrade","exception","Healing 6 (Razor Boomerang): the script heals allies a boomerang reaches, but no ally contact is on the wire (no checks)","equipped (all), not observed"},
        new[]{"WindStreamUpgrade","script","Wind Bomb landing spawns WindBombWindStreamArea (scripted above)","area present on all 52 landings"},
        new[]{"CrossCutUpgrade","script","X-Strike +CrossCutBaseDamage 2 on every hit, cross +CrossCutBonusDamage 4 on top; Spinning Boomerang +2 (v410 corrected: cross 24 = 12+2+4+6, EX 18 = 16+2)","v410 (261130-051444)"},
        new[]{"TurbulentStrikeUpgrade","script","synced TurbulentStrike on the boomerang: +BonusDamage 4","no v409 evidence"},
        new[]{"WindShieldUpgrade","exception","Tornado: WindShieldBuff ShieldValue 14 / 3 s, CooldownReduction 2","equipped v410, Tornado never cast"},
        new[]{"WindFuryUpgrade","exception","Wind Strike: HasteBuff 2 s / HasteBuffLesser 1 s","v410: HasteBuff 5 / HasteBuffLesser 1 spawned with the rite (Haste rows)"},
        new[]{"SurpriseAttackUpgrade","generic","X-Strike empowered variants (ability swap, cast pipeline); same X-Strike script","equipped v410, no empowered X-Strike object seen"},
        new[]{"ThrowingTechniqueUpgrade","generic","X-Strike Throwing Technique variants (MaxRange 9.35); same X-Strike script","no v409 evidence"},
        new[]{"TornadoBoomerangUpgrade","generic","Tornado -> TornadoBoomerang ability swap; the SpinningBoomerang script covers TornadoBoomerang","no v409 evidence"},
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(';');
            var keys = T.C.Keys.Where(k => prefixes.Any(p => p.Contains("|") ? k.StartsWith(p, StringComparison.Ordinal) : k.StartsWith(p + "|", StringComparison.Ordinal))).ToList();
            GateEvidence.Row(keys);
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = n == 0 ? row[2] + ", no v409 checks" : 100.0 * p2 / n >= 95 ? row[2] + ", gated" : row[2] + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(30) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        foreach (var kv in T.C.Where(kv => !KitTable.Any(r => r[4].Split(';').Any(p => p.Contains("|") ? kv.Key.StartsWith(p, StringComparison.Ordinal) : kv.Key.StartsWith(p + "|", StringComparison.Ordinal)))))
            Out.WriteLine("  other " + kv.Key + " " + kv.Value[1] + "/" + kv.Value[0]);
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p10", Math.Round(l[(int)(l.Count * 0.1)], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = TayaKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(TayaKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Taya kit scripts (dataserver/Kits/Taya; retail folder Characters\\Nomad, champion type Nomad 154382530) replay-seeded against the five v409 recordings with a Nomad (decoded with dataserver/data/v409; v409 gameplay = v410). Effects predicted by the scripts are compared with the recorded server on the same tick. Boomerang / Wind Strike / homing contacts use the recorded hit effects (EffectEventSpell with the type's hit effect asset); Wind Bomb landings use the Strikes Throw component on the recorded spawn seed." },
            { "summary", new Dictionary<string, object> { { "byVersion", GateEvidence.Summary() }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "replays", replays }, { "counts", Counts }, { "measuredSwitches", measured }, { "measuredAlternatives", Alternatives }, { "alternativesNote", "Alternative rates: one switch flipped at a time against the default configuration (rates of rows above TrackingMaxHits were measured with TrackingMaxHits on, baseline 96.42%; final baseline 96.57%)." }, { "kitTable", table }, { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] }, { "evidence", r[3] } }).ToList() },
            { "otherObjects", cat.Types.Where(x => x.Path != null && x.Path.StartsWith(TayaData.Folder, StringComparison.Ordinal) && !KitTable.Any(r => r[0] == x.Name) && !RiteTable.Any(r => r[0] == x.Name)).OrderBy(x => x.Name).Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "Nomad" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : OtherDecision(x.Name) } }).ToList() }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "remaining", Remaining }, { "changeRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes. recall:* rows count recorded Taya-owned buff spawns explained by a prediction on the same tick." } };
        Out.WriteLine(GateEvidence.Line());
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        foreach (var kv in Counts) Out.WriteLine("count " + kv.Key + " " + kv.Value);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        if (outPath != "-") File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p10 " + ((Dictionary<string, object>)dist[kv.Key])["p10"] + " p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"] + " n=" + kv.Value.Count);
        foreach (var kv in Fails) { Out.WriteLine("FAIL " + kv.Key); foreach (var s in kv.Value.Take(6)) Out.WriteLine("    " + s); }
        Out.WriteLine("wrote " + outPath);
    }
    static readonly List<object> Alternatives = new List<object> {
        Alt("ReductionCompounds", "true", 96.57, "false (single halving after the first hit)", 90.45),
        Alt("ReductionPerRepeatTarget", "false (any earlier hit of the boomerang)", 96.57, "true (repeat hit on the same target)", 87.03),
        Alt("RoundDamage", "true (Mathf.Round)", 96.57, "false", 92.58),
        Alt("XStrikeStunMaxAgeFrac", "0.5 (stun only on hits while age <= LifeTime/2)", 96.57, "0 (any first hit)", 96.14),
        Alt("XStrikeStunOnlyFirstHit", "false", 96.57, "true", 96.42),
        Alt("XStrikeCrossBonusDamage", "true (+6 inside the 0.1 s mark)", 96.57, "false", 96.24),
        Alt("TrackingFirstHitOnly", "true", 96.57, "false", 96.13),
        Alt("TrackingMaxHits", "false", 96.57, "true (bonus capped at MaxHits 5 per ultimate)", 96.42),
        Alt("WindBombSlow", "false", 96.57, "true (GradualSlow SlowDuration on landing)", 96.04),
        Alt("WindStreamSkipSpawnTick", "true", 96.57, "false", 95.9),
        Alt("WindStreamOnlyFirstTick", "false", 96.57, "true", 96.28),
        Alt("TargetRadiusInAreas", "true", 96.57, "false", 95.51),
        Alt("gate AttributeByDirection", "true (hit-effect Direction picks the boomerang)", 96.57, "false (approximate curve position)", 95.8),
        Alt("gate ParryNegatesBoomerangs", "false", 96.57, "true", 96.13),
        Alt("gate EnergyFloorWire", "false (fractional predictions within +-1)", 96.57, "true (floor shadow of internal energy)", 95.28),
        Alt("gate KnockbackPullClamp", "true", 96.57, "false", 96.57),
    };
    static object Alt(string sw, string chosen, double rate, string alt, double altRate) { return new Dictionary<string, object> { { "switch", sw }, { "chosen", chosen }, { "kitTableRate", rate }, { "alternative", alt }, { "alternativeRate", altRate } }; }
    static readonly List<string> Remaining = new List<string> {
        "Knockback TargetPosition rules: Wind Bomb pull (0.5 m median error from the post-move pose, 1/11 within 0.15 m) and Wind Strike push (1.4 m median, 0/6) are not settled; type and Duration match (11/11, 6/6).",
        "Tailwind: 11 of 47 predicted ally hastes are not on the wire although the ally is within 4 m (applied median 2.9 m, missed median 3.8 m); a further condition (line of sight, facing, ally state) is unknown.",
        "Wind Stream area: 5 predicted late-entry hastes are not on the wire while 12 late entries are; the entry rule is not settled.",
        "Energy: the Energy field arrives as whole numbers, so fractional boomerang gains (6 x 0.5^k) are scored within +-1 under their own check name; no consistent floor/round shadow fits. 38 Razor Boomerang (Haste) energy rises are missing on warm-up dummy hits (Energy stays at 9) - not a kit rule.",
        "Curve flight: RazorBoomerang / XStrike / SpinningBoomerang motion (RangeCurve, WidthCurve, TurnPoint, CurveWidth, wall reflection with UseReflectionVector) is not modelled; contacts in the gate come from the recorded hit effects. A host needs CurveProjectile / CurveProjectile2 motion and contact events (once per pass, reflected direction after a wall).",
        "Not scripted (no or too little v409 evidence): Tornado / TornadoBuff travel (4 casts), Zephyr, VortexArea pull, WindStrikeGale projectile slow, Cyclone wall stun, Wind Shield, Wind Fury, Breath of Air heal, Turbulent Strike, Cross Cut, Throwing Technique / Surprise Attack variants (same X-Strike script), CompanionCallCancel.",
        "27 '(none predicted, no damage)' energy rises (+25 / +8) are arena energy pickups, not kit.",
    };
    static string OtherDecision(string n) { return "no v409 evidence / not scripted"; }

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
