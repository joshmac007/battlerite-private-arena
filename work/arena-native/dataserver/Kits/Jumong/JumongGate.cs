// JumongGate.exe [gameRoot] [out.json|-] [--replays a,b] [--replays-dir <dir>[,<dir>]] [--variant name=value ...] [--data <v409 dir>]
// 2026-11-30: reads every v409 AND v410 recording with the champion (v410 with the retail schema NetworkSchema.Default) plus any
// --replays-dir folder (e.g. a friend's recordings of the same matches: a recording of a match already counted replaces it only when its
// client played this champion, otherwise it is dropped; Kits/Tools/GateEvidence.cs). Report summary.byVersion = v409 / v410 / combined.
// Statements below that say "no v410 recording" predate this; the v410 evidence notes are in the report findings and dataserver/README.md.
// Replay-seeded gate for the Jumong kit scripts (Kits/Jumong/JumongKit.cs; retail folder Characters\Seeker, champion type Seeker). Jumong has no
// v410 recording: the evidence is the 4 installed v409 recordings with a Seeker, decoded with the v409 schema in dataserver/data/v409
// (NetworkStructure.bin + Gameplay.go.bin). v409 -> v410 changes only SharedSeason* types (Data host - v409 round trip.json), so the v410 retail
// catalog supplies the constants. Same host model as BlossomGate: the gate mirrors the recorded world tick by tick, creates a KitObject for every
// Jumong-owned object a script drives (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like
// MatchSim would, and compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : predicted Damage by Jumong vs his Damage stat rise
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted effective heals (min(amount, MaxRecoveryHealth - Health)) vs his Support stat rise (mark self heals)
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, SlowFactor, knockback TargetPosition) vs recorded Jumong-owned buff spawns
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
// Host events: projectile hits = recorded removal Target; silent removals (HuntingArrow hits carry no payload) = the Projectile component's own
// contact (else the nearest enemy within SilentReach); carrying projectiles (DragonSlayer) = the component's contact while the flight goes on;
// releases = AbilityCastCount steps attributed to CastingAbilityType. JUMONG_TRACE=<recording>:<from>-<to> prints owned spawns/removals/effects;
// JUMONG_DIAG_KB=1 prints knockbacks; JUMONG_FAILS=<n> keeps more failure examples.
// Report: outputs/Data host - Jumong kit gate.json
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
using DataHost.Kits.Jumong;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class JumongGate
{
    static TextWriter Out;
    static readonly string[] V409 = { "240325-064701", "240402-053145", "240725-044814", "250728-061428" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;
    const int ReplacedPayload = 236468642, RangeEnd = -1913042087, WallPayload = -659385717;
    const string Champion = "Seeker";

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
    static bool SeenField(EntityState e, string name) { for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i] && e.Schema.Fields[i].Name == name) return true; return false; }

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
        if (!pass && detail != null) { detail = Rec + " " + detail; List<string> l; if (!Fails.TryGetValue(obj + "|" + check, out l)) Fails[obj + "|" + check] = l = new List<string>(); if (l.Count < FailCap) l.Add(detail); }
    }
    static readonly int FailCap = Environment.GetEnvironmentVariable("JUMONG_FAILS") != null ? int.Parse(Environment.GetEnvironmentVariable("JUMONG_FAILS")) : 15;
    static readonly SortedDictionary<string, List<double>> Dist = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
    static void Measure(string k, double v) { List<double> l; if (!Dist.TryGetValue(k, out l)) Dist[k] = l = new List<double>(); l.Add(v); }
    static readonly SortedDictionary<string, int> Releases = new SortedDictionary<string, int>(StringComparer.Ordinal);
    static readonly SortedDictionary<string, int> CastObjectSpawns = new SortedDictionary<string, int>(StringComparer.Ordinal);
    static readonly SortedDictionary<string, int> Removals = new SortedDictionary<string, int>(StringComparer.Ordinal);
    static readonly SortedDictionary<string, int> SilentRemovals = new SortedDictionary<string, int>(StringComparer.Ordinal);
    static float SilentReach = 1.5f;
    static readonly SortedDictionary<string, int> OwnedSpawns = new SortedDictionary<string, int>(StringComparer.Ordinal);
    static void Inc(SortedDictionary<string, int> d, string k) { int n; d.TryGetValue(k, out n); d[k] = n + 1; }

    // ------------------------------------------------------------ mirrors
    sealed class Char
    {
        public EntityState E; public EntityId Id; public int Team; public float Radius = 0.5f;
        public Vector2 Pos; public bool HasPos;
        public double Health = double.NaN, MaxRecovery = double.NaN, Energy, Damage, Support; public bool HaveStats;
        public bool Dead, UnHitable, Dummy; public int LastCastCount = -1; public double DmgPrev = -1;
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
        public int PierceSeen; public bool CarryHit;
    }

    static string FindReplay(string root, string rn)
    {
        foreach (var dir in GateEvidence.BaseDirs(root))
        {
            if (!Directory.Exists(dir)) continue;
            var f = Directory.GetFiles(dir, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn));
            if (f != null) return f;
        }
        return null;
    }

    static int Run(string[] args, string root)
    {
        var replays = V409; GateEvidence.ParseArgs(args);
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string dataDir = null; for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--data") dataDir = args[i + 1];
        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        if (dataDir == null) dataDir = Path.GetFullPath(Path.Combine(exeDir, @"..\data\v409"));
        if (!File.Exists(Path.Combine(dataDir, "NetworkStructure.bin"))) dataDir = Path.Combine(root, @"Old\409");
        string repo = Path.GetFullPath(Path.Combine(exeDir, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--replays-dir" || args[i - 1] == "--variant" || args[i - 1] == "--data"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Jumong kit gate.json");

        var schema = NetworkSchema.LoadClient(dataDir, new NetworkSchemaOptions { GameplayVersion = 409 });
        Out.WriteLine("v409 schema " + schema.NumTypes + " types from " + dataDir);
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        JumongKit.Install(cat);
        var D = JumongKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(JumongData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var abilityCast = new Dictionary<int, int>();   // ability -> cast object
        foreach (var t in cat.Types.Where(t => kitTypes.Contains(t.Id) && t.Is("Ability"))) { int co = t.TypeId("CastObject"); if (co != 0) abilityCast[t.Id] = co; }
        var replayInfo = new List<object>();

        var baseFiles = new List<string>();
        foreach (var rn in replays)
        {
            var file = FindReplay(root, rn);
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
            try { map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12"); map.SetCollision(MapGeometry.SpawnBlock, false); }
            catch (Exception ex) { Out.WriteLine(rn + ": map " + hdr.Map + " not loaded (" + ex.GetType().Name + "); walls off"); map = null; }
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, fschema).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, fschema);
            var chars = new Dictionary<EntityId, Char>(); var jumong = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs }; DiagBuffs = buffs; DiagCat = cat;
            int ticks = 0, objects = 0, releases = 0;
            foreach (var t in w.Ticks())
            {
                ticks++;
                ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                foreach (var e in t.Spawned)
                    if (e.Has("Health") && e.Has("MaxHealth"))
                    {
                        RetailState rs; var ct = cat.Get(e.TypeId);
                        var c = new Char { E = e, Id = Id(e), Dummy = e.TypeName == "ArenaDummy", Radius = ct != null && ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                        if (e.TypeName == Champion) jumong.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (jumong.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null) continue;   // every champion (enemy rites: Dehydration)
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                // releases: AbilityCastCount steps on Jumong (spec R2), attributed to CastingAbilityType
                foreach (var b in jumong)
                {
                    Char bc; if (!chars.TryGetValue(b, out bc) || !(t.Spawned.Contains(bc.E) || t.Updated.Contains(bc.E)) || !SeenField(bc.E, "AbilityCastCount")) continue;
                    int n = (int)F(bc.E, "AbilityCastCount", -1);
                    if (bc.LastCastCount >= 0 && n > bc.LastCastCount)
                    {
                        int ab = TypeRef(bc.E, "CastingAbilityType"); RetailType at; string an = ab != 0 && cat.TryGet(ab, out at) ? at.Name : "?";
                        for (int k = bc.LastCastCount; k < n; k++) { Inc(Releases, an); releases++; }
                    }
                    if (n >= 0) bc.LastCastCount = n;
                }

                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    if (o == null) continue;
                    EntityId champ;
                    if (jumong.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e); Inc(OwnedSpawns, e.TypeName + (Ref(e, "Target") != null ? " ->" + (jumong.Contains(Ref(e, "Target").Value) ? "self" : "other") : ""));
                    if (abilityCast.ContainsValue(e.TypeId)) Inc(CastObjectSpawns, e.TypeName + (KitRegistry.Get(e.TypeId) != null ? " (scripted)" : ""));
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                foreach (var e in t.Updated)
                {
                    Live lu; if (!live.TryGetValue(e, out lu) || lu.O == null) continue;
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e);
                }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // 1. OnTick for objects live before this tick
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                // 2. new objects: OnSpawn + OnTick
                foreach (var e in spawnedOwned)
                {
                    var type = cat.Get(e.TypeId); if (type == null) continue;
                    var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (ProjectileDef.IsProjectileFamily(type) && kitTypes.Contains(e.TypeId) && !type.Is("AOEProjectile")) StartFlight(e, type, champ, t.Ms, live);
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++; if (l.P != null) ko.Component = l.P;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts: projectile flights (component; pierce hits from the component) and recorded projectile hits
                foreach (var l in live.Values.ToList())
                {
                    if (l.P == null || (l.P.Removed && !(CarryTypes.Contains(l.Type) && !l.CarryHit))) continue;
                    if (!l.P.Removed) l.P.Tick(ctx);
                    if (l.O != null && !l.CarryHit && CarryTypes.Contains(l.Type) && l.P.Removal != null && l.P.Removal.Kind == RemovalKind.Hit && t.Ms > l.P.Removal.Millis + (CarryDelayTicks > 0 ? 1 : 0))
                    {
                        // carrying projectile (DragonSlayer): the contact does not remove it; the host reports the hit when the component finds it
                        l.CarryHit = true; var cv = ctx.Views.FirstOrDefault(v => v.Id == l.P.Removal.Target);
                        if (cv.Id == l.P.Removal.Target) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, cv, l.P.Position); }
                    }
                    if (l.O != null && l.P.Def.Piercing)
                        while (l.PierceSeen < l.P.PierceHits.Count)
                        {
                            var tid = l.P.PierceHits[l.PierceSeen++]; var view = ctx.Views.FirstOrDefault(v => v.Id == tid);
                            if (view.Id == tid) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                        }
                }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    EntityId? tid = null;
                    var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target") ?? rem.Fields.FirstOrDefault(f => f.Name == "LastTargetHit"); if (tf != null) tid = RefField(tf);
                    if (l.P != null && tid == null && rem.Fields.Count == 0)
                    {
                        // silent removal (HuntingArrow hits carry no payload): the host's own contact = the Projectile component's hit,
                        // else the nearest enemy character within reach of the projectile position (measured, see findings)
                        var pr = l.P.Removal; string via;
                        if (pr != null && pr.Kind == RemovalKind.Hit && Math.Abs(pr.Millis - t.Ms) <= 70) { tid = pr.Target; via = "component"; }
                        else
                        {
                            Char oc; int team = chars.TryGetValue(l.Owner, out oc) ? oc.Team : -1; float best = float.MaxValue; EntityId bid = default(EntityId);
                            foreach (var c in chars.Values) { if (c.Team == team || c.Dead || !c.HasPos) continue; float dd = V2.Dist(CurrentPos(c), l.P.Position) - c.Radius; if (dd < best) { best = dd; bid = c.Id; } }
                            if (best <= SilentReach) { tid = bid; via = "nearest"; } else via = "none";
                        }
                        Inc(SilentRemovals, l.Type + " " + via);
                        if (tid != null) Check(l.Type, "flight:silentHit(component)", via == "component", "t" + t.Number + " silent removal; component " + (pr == null ? "none" : pr.ToString()));
                    }
                    else if (l.P != null) ScoreFlight(l, rem, t, chars, tid);
                    if (l.O == null || l.P == null || tid == null) continue;
                    var view = ctx.Views.FirstOrDefault(v => v.Id == tid.Value);
                    if (view.Id == tid.Value) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                }
                // 4. post-move: OnMoved, then removals
                ctx.PostMove = true;
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, Reason(kv.Value.Record)); }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                foreach (var kv in removedBy) if (owned.ContainsKey(Id(kv.Key))) Inc(Removals, kv.Key.TypeName + " " + Reason(kv.Value.Record) + " [" + string.Join(",", kv.Value.Record.Fields.Select(f => f.Name ?? f.Hash.ToString()).OrderBy(x => x)) + "]");
                if (TraceRec == rn && t.Number >= TraceFrom && t.Number <= TraceTo) Trace(t, jumong, chars, owned, removedBy, ctx);
                // 5. compare
                Compare(ctx, t, jumong, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
                    var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0), Stacks = Math.Max(1, (int)F(e, "Stacks", 1)) };
                    buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                }
                Advance(chars, t);
            }
            Out.WriteLine(rn + ": Seeker " + string.Join(",", jumong) + " ticks " + ticks + " releases " + releases + " scripted objects " + objects + (map == null ? " (no map)" : ""));
            if (jumong.Count > 0) GateEvidence.Used(file, GateEvidence.Version);
            if (jumong.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "folder", Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))) + "\\" + Path.GetFileName(Path.GetDirectoryName(file)) }, { "gameplayVersion", hdr.GameplayVersion }, { "matchType", hdr.MatchType }, { "seeker", jumong.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "releases", releases }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    static string Reason(RemovalRecord rem)
    {
        if (rem.Fields.Any(f => f.Name == "Target")) return KitRemoveReason.Hit;
        if (rem.Fields.Any(f => f.Hash == RangeEnd)) return KitRemoveReason.RangeEnd;
        if (rem.Fields.Any(f => f.Hash == WallPayload)) return KitRemoveReason.Wall;
        if (rem.Fields.Any(f => f.Name == "Negated")) return KitRemoveReason.Blocked;
        if (rem.Fields.Any(f => f.Name == "Interrupted")) return KitRemoveReason.Interrupted;
        if (rem.Fields.Any(f => f.Hash == ReplacedPayload)) return KitRemoveReason.Replaced;
        if (rem.Fields.Any(f => f.Name == "Duration")) return KitRemoveReason.Duration;
        if (rem.Fields.Any(f => f.Name == "LastTick")) return KitRemoveReason.LastTick;
        if (rem.Fields.Any(f => f.Name == "LastTargetHit")) return KitRemoveReason.Hit;
        if (rem.Fields.Count == 0) return KitRemoveReason.Expired;
        return "Other";
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        var f = typeof(JumongKit.Measured).GetField(p[0]); if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    static KitEffect Marker(Live l) { return new KitEffect { Kind = (KitEffectKind)(-1), Cause = l.O != null ? l.O.Id : Id(l.E), Note = l.Type }; }
    static Vector2 CurrentPos(Char c) { var m = c.E.Movement; if (m != null && m.HasPosition) return m.Position; var fp = Vec(c.E, "Position"); return fp ?? c.Pos; }

    static void Seed(StateBag s, string name, EntityState e)
    {
        GameValue v; if (!e.TryGet(name, out v)) return;
        { var str = v.ToString(); if (str.Contains("X:") && str.Contains("Y:")) { var p = Vec(e, name); if (p.HasValue) { s[name] = p.Value; return; } } }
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
            c.DmgPrev = F(e, "Damage", c.DmgPrev); c.Health = F(e, "Health", c.Health); c.MaxRecovery = F(e, "MaxRecoveryHealth", F(e, "MaxHealth", c.MaxRecovery));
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
        live[e] = new Live { E = e, Type = type.Name, P = p, Owner = champ };
    }
    static void ScoreFlight(Live l, RemovalRecord rem, ReplayTick t, Dictionary<EntityId, Char> chars, EntityId? tid)
    {
        bool isChar = tid.HasValue && chars.ContainsKey(tid.Value);
        bool range = rem.Fields.Any(f => f.Hash == RangeEnd);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : "other";
        if (l.P.Def.Piercing && isChar) kind = "lastTarget";
        if (kind == "other" || kind == "lastTarget") { Check(l.Type, "flight:" + kind + "(consistent)", pr == null || pr.Millis >= t.Ms || kind == "lastTarget", "t" + t.Number + " predicted " + pr + " payload " + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString()))); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : pr.Kind == RemovalKind.RangeEnd);
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // ------------------------------------------------------------ comparison
    static readonly HashSet<string> NotPredicted = new HashSet<string>(StringComparer.Ordinal) { "BlackArrow", "ProwlBuff", "RecastBuff",
        "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell", "VoiceOverEffectEvent" };
    static readonly HashSet<string> SpawnRecall = new HashSet<string>(StringComparer.Ordinal) { };
    /// <summary>Carry contact delay after the component hit tick (measured: 0 -> 4/10 ControlDebuff, 1 -> 2/10; the component is early by one tick on some flights).</summary>
    static int CarryDelayTicks = 0;
    static readonly HashSet<string> CarryTypes = new HashSet<string>(StringComparer.Ordinal) { "DragonSlayer" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> jumong, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, JumongData D, Dictionary<EntityState, Live> live)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.Dummy; };

        // effective heal per recipient this tick: min(sum, MaxRecoveryHealth - Health) on the previous tick's values
        var healEff = new Dictionary<int, double>();
        foreach (var g in effects.Select((kv, i) => new { kv, i }).Where(x => x.kv.Value.Kind == KitEffectKind.Heal).GroupBy(x => x.kv.Value.Target))
        {
            Char tc; double room = chars.TryGetValue(g.Key, out tc) && !double.IsNaN(tc.Health) ? Math.Max(0, tc.MaxRecovery - tc.Health) : 1e9;
            if (tc != null && tc.Dead) room = 0;
            foreach (var x in g) { double eff = Math.Min(room, x.kv.Value.Amount); room -= eff; healEff[x.i] = eff; }
        }
        var effList = effects.Select((kv, i) => new { kv, i }).ToList();

        foreach (var a in jumong)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sup = F(c.E, "Support", 0);
            var mineNow = effList.Where(x => x.kv.Value.Source == a || (x.kv.Value.Kind == KitEffectKind.Energy && x.kv.Value.Target == a)).Select(x =>
            {
                var ef = x.kv.Value;
                if (ef.Kind == KitEffectKind.Heal)
                {
                    ef.Amount = (float)healEff[x.i]; ef.Duration = ef.Amount;   // Support credit = effective heal
                }
                return new KeyValuePair<string, KitEffect>(x.kv.Key, ef);
            }).ToList();
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Support = sup; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, dsu = sup - c.Support;
            var mine = c.Pending.Concat(mineNow).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? (c.Visible ? "(none predicted)" : "(none predicted, Jumong not visible)") : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " " + a + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + "->" + kv.Value.Target + "(" + CharType(chars, kv.Value.Target) + "):" + kv.Value.Amount.ToString("0.###") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? (c.Visible ? "(none predicted)" : "(none predicted, Jumong not visible)") : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " " + a + " dEnergy " + de.ToString("0.##") + " predicted " + pe + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key + ":" + kv.Value.Amount)) + "]");
            }
            double ph = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Sum(kv => kv.Value.Duration);
            if (mine.Any(kv => kv.Value.Kind == KitEffectKind.Heal && kv.Value.Amount > 0) || dsu > 0.001)
            {
                var hc = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal && kv.Value.Amount > 0).Select(kv => kv.Key).Distinct().ToList();
                string hk = hc.Count == 0 ? (c.Visible ? "(none predicted)" : "(none predicted, Jumong not visible)") : hc.Count == 1 ? hc[0] : "(mixed)";
                Check(hk, "heal(support)", Math.Abs(dsu - ph) < Quant, "t" + t.Number + " " + a + " dSupport " + dsu.ToString("0.###") + " predicted " + ph.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Key + "->" + kv.Value.Target + "(" + CharType(chars, kv.Value.Target) + "):" + kv.Value.Amount.ToString("0.###") + "(" + kv.Value.Note + ")")) + "] rises: " + HealthRises(chars, c.Team));
            }
            c.Damage = dmg; c.Energy = en; c.Support = sup;
        }

        // buffs: predicted ApplyBuff / Knockback vs recorded owned buff spawns
        var used = new HashSet<EntityState>();
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Source) || !visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            { Char dc; if (chars.TryGetValue(ef.Target, out dc) && F(dc.E, "Health", 1) <= 0) { T.Add("(target killed by the hit)|" + kv.Key + " buff", true); continue; } }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target && owned.ContainsKey(Id(e)) && owned[Id(e)] == ef.Source);
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + "(" + CharType(chars, ef.Target) + ")" + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.ApplyBuff && ef.Amount > 0 && SeenField(m, "SlowFactor")) Check(kv.Key, "slowFactor:" + bname, Math.Abs(F(m, "SlowFactor", -1) - ef.Amount) < 0.006, "t" + t.Number + " recorded " + F(m, "SlowFactor", -1) + " predicted " + ef.Amount);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition");
                if (tp.HasValue)
                {
                    Char tk; var p0 = chars.TryGetValue(ef.Target, out tk) ? CurrentPos(tk) : ef.Position - ef.Direction * ef.Amount;
                    var want = p0 + ef.Direction * ef.Amount;
                    var spec = KnockbackRules.For(cat.Find(kv.Key));
                    if (spec != null && tk != null)
                    {
                        var sp2 = new KnockbackSpec { Type = spec.Type, Def = spec.Def, From = spec.From, MoveFactor = spec.MoveFactor, Range = ef.Amount, Duration = ef.Duration, Influence = spec.Influence, CanCastAbilities = spec.CanCastAbilities };
                        var hit = new KnockbackHit { TargetPos = p0, OwnerPos = p0 - ef.Direction, SourceCenter = p0 - ef.Direction, SourceDirection = ef.Direction, OwnerAim = ef.Direction,
                            InputDirection = Vec(tk.E, "InputDirection") ?? default(Vector2), MovementSpeed = (float)F(tk.E, "MovementSpeed", 0) };
                        Vector2 kdir; float kdur; KnockbackRules.Plan(sp2, hit, out want, out kdur, out kdir);
                    }
                    Measure(kv.Key + " knockback TargetPosition error without input influence (m)", V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount));
                    double err = V2.Dist(tp.Value, want); Measure(kv.Key + " knockback TargetPosition error (m)", err);
                    Measure(kv.Key + " knockback |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    if (DiagKb) Out.WriteLine("KB " + kv.Key + " t" + t.Number + " note " + ef.Note + " predicted " + ef.Amount.ToString("0.00") + "/" + ef.Duration + " |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00") + " dur " + F(m, "Duration", -1) + " err " + err.ToString("0.00"));
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00") + " |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || NotPredicted.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            if (!visible(Ref(e, "Target") ?? default(EntityId)) || !visible(owned[Id(e)])) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + "(" + CharType(chars, Ref(e, "Target") ?? default(EntityId)) + ") ability " + abn + " Duration " + F(e, "Duration", -1));
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // spawns: predicted Spawn vs recorded owned spawns of that type this tick
        var usedS = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Spawn))
        {
            var ef = kv.Value; string sname = Name(cat, ef.TypeId);
            if (!visible(ef.Source)) { T.Add("(not visible to the recorder)|" + kv.Key + " spawn", true); continue; }
            var m = spawnedOwned.FirstOrDefault(e => !usedS.Contains(e) && e.TypeId == ef.TypeId && owned[Id(e)] == ef.Source);
            Check(kv.Key, "spawn:" + sname, m != null, "t" + t.Number + " predicted " + sname + " at " + ef.Position + " (" + ef.Note + "); recorded owned spawns: " + string.Join(",", spawnedOwned.Select(e => e.TypeName)));
            if (m == null) continue;
            usedS.Add(m);
            var rp = SeenField(m, "StartPosition") ? Vec(m, "StartPosition") : Vec(m, "Position");
            if (rp.HasValue) { double err = V2.Dist(rp.Value, ef.Position); Measure(kv.Key + " -> " + sname + " spawn position error (m)", err); Check(kv.Key, "spawnPosition<=0.15:" + sname, err <= 0.15, "t" + t.Number + " recorded " + rp.Value + " predicted " + ef.Position + " (" + ef.Note + ")"); }
        }
        foreach (var e in spawnedOwned)
        {
            if (!SpawnRecall.Contains(e.TypeName)) continue;
            if (!visible(owned[Id(e)])) continue;
            Check("recall:spawn " + e.TypeName, "explained", usedS.Contains(e), "t" + t.Number + " recorded " + e.TypeName + " spawn at " + Vec(e, "Position") + " not predicted");
        }
    }

    /// <summary>Diagnostics: allied health changes this tick (Health now - previous tick's).</summary>
    static string HealthRises(Dictionary<EntityId, Char> chars, int team)
    {
        Func<Char, string> star = x => "";
        return string.Join(" ", chars.Values.Where(x => x.Team == team && !double.IsNaN(x.Health)).Select(x => new { x, d = F(x.E, "Health", x.Health) - x.Health, dd = x.DmgPrev >= 0 ? F(x.E, "Damage", x.DmgPrev) - x.DmgPrev : 0 }).Where(z => Math.Abs(z.d) > 0.01 || z.dd > 0.01)
            .Select(z => z.x.Id + "(" + z.x.E.TypeName + star(z.x) + BuffNames(z.x.Id) + ")" + (z.d > 0 ? "+" : "") + z.d.ToString("0.##") + "/room" + (z.x.MaxRecovery - z.x.Health).ToString("0.#") + (z.dd > 0.01 ? " dmg+" + z.dd.ToString("0.##") : "")));
    }
    static bool DiagKb = Environment.GetEnvironmentVariable("JUMONG_DIAG_KB") == "1";
    static Dictionary<EntityId, List<KitBuffView>> DiagBuffs; static RetailCatalog DiagCat;
    static string BuffNames(EntityId id) { List<KitBuffView> l; if (DiagBuffs == null || !DiagBuffs.TryGetValue(id, out l) || l.Count == 0) return ""; return "{" + string.Join(",", l.Select(b => Name(DiagCat, b.TypeId))) + "}"; }
    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefixes (';')
        new[]{"HuntingArrow","Projectile","script","flight = Projectile; hit Damage 16 + EnergyGain 8 (characters); consumes Hunter's Mark: owner heals Mark.Healing 12, DeathMark +3 damage. Hits are silent removals (no payload): the host's own contact","HuntingArrow"},
        new[]{"SteadyShot","Projectile","script","flight = Projectile; hit Damage 28 + EnergyGain 12, Knockback 0.15 s along Direction, distance lerp(MaxKnockbackRange 0.8 -> MinKnockbackRange 0.4) by travel/Range; consumes the mark; PerfectShot Stun 0.5 s","SteadyShot"},
        new[]{"BlackArrowProjectile","Projectile","script","flight = Projectile (spawned by the BlackArrow hop); hit Damage 8 + EnergyGain 6; consumes a live mark (BuffTypeConsume); does not apply one","BlackArrowProjectile"},
        new[]{"GuidedArrow","Projectile","script","BouncingProjectile legs (each its own entity); hit Damage 6 + Hunter's Mark 3 s","GuidedArrow"},
        new[]{"RainOfArrows","Ticks area","script","Throw creates it; 4 ticks at k x 1.8/3 s from the tick after the spawn; per tick Damage 20/4 + Slow 1 s (SlowFactor 0.2, Hail 0.4) to enemies in Radius 2; first tick Hunter's Mark; energy per target: 3 on its first hit, 1 on later hits","RainOfArrows;recall:Slow"},
        new[]{"BearTrap","Effects","script","BearTrapThrow(/Second, Trapper) creates it; on its silent removal every enemy within EnterRadius 1.2 (+SpellCollisionRadius, pre-move poses): Immobilize 1.8 s + EnergyGain 5 each; DisablingTrap / DeadlyTrap / MarkedPrey debuffs","BearTrap;recall:Immobilize;recall:DisablingTrapDebuff"},
        new[]{"ProwlBuff","Effects","script","self haste/stealth buff (Effects); enemies within Radius 1 (+SpellCollisionRadius) of Jumong get Hunter's Mark once","ProwlBuff"},
        new[]{"DragonSlayer","Projectile","script","carrying projectile: first enemy hit takes MinDamage 45 + 15 x ChargeupFraction and DragonSlayerControlDebuff 3 s (carried); flight end: DragonSlayerStun 1.2 s; later contacts TargetDamage 30","DragonSlayer;recall:DragonSlayerStun;recall:DragonSlayerControlDebuff"},
        new[]{"SeekersArrow, SeekersArrowOrb","Projectile","script","EX M2 (4 releases): Damage 12, consumes the mark; orb GradualSlow","SeekersArrow"},
        new[]{"SeekersMarkBuff","Effects","script (helper)","Hunter's Mark: applied by Rain first tick / Guided Arrow / Prowl / MarkedPrey; consumed (removal payload Damage) by Hunting Arrow, Steady Shot, Black Arrow, Seeker's Arrow","recall:SeekersMarkBuff"},
    };
    static readonly string[][] RiteTable = {
        new[]{"HailUpgrade","script, gated","RainOfArrowsScript: Slow factor = HailFactor 0.4 (346/346)"},
        new[]{"DisablingTrapUpgrade","script, gated","BearTrapScript: DisablingTrapDebuff with the Immobilize (130/132)"},
        new[]{"TrapperUpgrade","generic","second trap (BearTrapThrowSecond, Strikes Throw); each trap scripted alike"},
        new[]{"PerfectShotUpgrade","script, gated","SteadyShotScript: Stun StunDuration 0.5 on hit (65/68)"},
        new[]{"DeathMarkUpgrade","script, gated","JumongData.Consume: DeathMarkDamage 3 on mark consumption (in the damage checks)"},
        new[]{"PowerShotUpgrade","script, unmeasured","SteadyShotScript: +BonusDamage 6, PowerShot knockback 0.5-2.5 / 0.2 s (no v409 recording equips it)"},
        new[]{"RejuvenatingShotUpgrade","script, unmeasured","SteadyShotScript: mark heal + BonusHealing 10 + Healing 6 on the consume (v410 2/2 consume heals 28)"},
        new[]{"ViperUpgrade","script, unmeasured","BlackArrowScript: GradualHaste ViperFactor 0.6 / 1.5 s on the owner at the hop start (no recording)"},
        new[]{"PrecisionUpgrade","script, unmeasured","BlackArrowProjectileScript: +PrecisionDamage 4, +EnergyBonus 4 (no recording)"},
        new[]{"DeadlyTrapUpgrade","script, unmeasured","BearTrapScript: DeadlyTrapDebuff (detonation by TriggeringObjects not scripted; no recording)"},
        new[]{"MarkedPreyUpgrade","script, unmeasured","BearTrapScript: Hunter's Mark on the trapped enemy (no recording)"},
        new[]{"DeadeyeUpgrade","script, unmeasured","DragonSlayerScript: + MinDamage 5 .. MaxDamage 15 by charge (no recording)"},
        new[]{"MarksmanUpgrade","generic","Black Arrow recast (cast pipeline / Rites engine)"},
        new[]{"PantherUpgrade","generic","Prowl cooldown reduction (Rites engine)"},
        new[]{"ArrowStormUpgrade","script, unmeasured","RainOfArrowStorm uses RainOfArrowsScript (Damage 24, Radius 2.2)"},
    };
    static readonly string[][] OtherObjects = {
        new[]{"Seeker","champion","Jumong (ledger 39373466)"},
        new[]{"HuntingArrowAbility, SteadyShotAbility, SteadyShotRecastAbility, BlackArrowAbility, BlackArrowRecastAbility, RainOfArrowsAbility, RainOfArrowsRecastAbility, BearTrapAbility, ProwlAbility, DragonSlayerAbility, GuidedArrowAbility, SeekersArrowAbility","Cast","ability rows: release timing / energy / cooldown / recast windows by the Cast library; not kit scripts"},
        new[]{"SteadyShotRecast, BlackArrowRecast, RainOfArrowsRecast, RainOfArrowStormRecast (Recastable), RecastBuff","Cast","recast objects (not synced); RecastBuff on Jumong"},
        new[]{"BearTrapThrow, BearTrapThrowSecond, RainOfArrowsThrow, RainOfArrowStormThrow","Strikes","Throw component (landing creates BearTrap / RainOfArrows)"},
        new[]{"BlackArrow","Movement","TravelBuff hop (4 m, TravelTowardsMoveDirection) spawning BlackArrowProjectile; Viper only in the script"},
    };
    static readonly List<string> Findings = new List<string> {
        "Jumong's retail folder is Characters\\Seeker (champion type Seeker 39373466 = ledger id). No v410 recording has one; 4 installed v409 recordings do (240325-064701, 240402-053145, 240725-044814, 250728-061428; 15 Seeker entities), decoded with dataserver/data/v409 (NetworkSchema.LoadClient, GameplayVersion 409); constants from the v410 RetailCatalog. Every recorded Jumong runs the same rites: Hail, DisablingTrap, Trapper, PerfectShot, DeathMark - the other rites are scripted from data but unmeasured.",
        "Releases (AbilityCastCount x CastingAbilityType): HuntingArrow 564, BearTrap 217, RainOfArrows 196 (+19 recast), BlackArrow 177 (+37 recast), SteadyShot 148 (+8 recast), DragonSlayer 25, Prowl 24, GuidedArrow 12, SeekersArrow 4.",
        "Hunting Arrow hits are silent removals (no Target payload, 304 'Expired' removals): the Projectile component predicts the hit on the same tick 295/302 (7 by nearest enemy within 1.5 m, 2 unresolved). Damage 16 + EnergyGain 8 per character hit.",
        "Hunter's Mark (SeekersMarkBuff, Duration 3): applied by Rain of Arrows' first tick (121/123), Guided Arrow (14/14) and Prowl (enemies within Radius 1 of Jumong: 3/5); Black Arrow does NOT apply it (0/73 hits) despite its BuffType. Consumption (removal payload 'Damage', 61) by Hunting Arrow, Steady Shot, Black Arrow (BuffTypeConsume) and Seeker's Arrow heals Jumong Mark.Healing 12 (Support stat = effective self heal: 39/40) and with DeathMark deals +3. Dragon Slayer does not consume it.",
        "Steady Shot: Damage 28 + EnergyGain 12; Knockback 0.15 s along Direction whose distance falls linearly with the distance travelled, MaxKnockbackRange 0.8 at the start to MinKnockbackRange 0.4 at Range 10.5 (69/69 within 0.35 m, 0.03 m median with input influence; constant 0.8: 41/69). PerfectShot: Stun 0.5 s on every hit (65/68).",
        "Rain of Arrows (TickOnImpact, TickCount 4, Duration 1.8): the first tick fires the tick after the spawn; per tick Damage 5 + Slow 1 s to enemies in Radius 2; Hail replaces SlowFactor 0.2 with HailFactor 0.4 (346/346); first tick also marks. Energy: each target's first hit gives EnergyGainInitial 3, later hits EnergyGain 1 (EnergyGainTotal 6 = 3+1+1+1 per target): 204/205 (once per tick capped at 6: 102/211; per target 3 only on tick 0: 186/205).",
        "Bear Trap: removed silently at ActivationTime 0.5 s (or later) when sprung; every enemy within EnterRadius 1.2 + SpellCollisionRadius on pre-move poses is Immobilized 1.8 s (+DisablingTrapDebuff) and gives EnergyGain 5 each (two dummies: +10). Pre-move 132/134 vs post-move 125/127 (11 unexplained); nearest-only: 119/121 with 17 unexplained; 279 traps expire with Duration=True.",
        "Dragon Slayer carries its first target (DragonSlayerControlDebuff 3 s, the arrow keeps flying) and stuns it (DragonSlayerStun 1.2 s) when the flight ends (6/6 stun recall). Damage = MinDamage 45 + 15 x ChargeupFraction (synced; t2988 57.8 at 0.85). The Projectile component finds the carry contact on the recorded tick on some flights and one tick early on others (ControlDebuff 2-4/10); 25 releases only.",
        "Open: '(none predicted)' Support rises (74: +6..+22 with no Jumong heal; likely arena equipment / ally-credit stats, not kit), Energy +25/+50 jumps (round/arena energy), damage amplification x1.15 on some hits (target/item modifiers: 10 HuntingArrow + 4 SteadyShot misses), Guided Arrow bounce-leg flights (7/17), Dragon Slayer carry timing, DeadlyTrap detonation by TriggeringObjects.",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Components/Projectile + host: silent projectile removals (HuntingArrow, DragonSlayer, SeekersArrow end without a Target payload) - the host must call OnHit from the component's own contact, not from a recorded payload; the gate does this (component 295/302).",
        "Components/ProjectileRules: a 'carrying' projectile rule (DragonSlayer: first contact does not remove it; target attached via CCType for CCDuration, flight end applies BuffType) - hosts call OnHit on the contact tick without ending the flight. The component's contact tick is one tick early on about half of the DragonSlayer flights.",
        "Movement/KnockbackRules: SteadyShot (MinKnockbackRange/MaxKnockbackRange) uses the same travel-scaled rule as ForceOfNatureProjectile: distance = lerp(Max, Min, travel/Range); VariableRange today returns MaxRange.",
        "Effects/Ticks: Rain of Arrows (TickOnImpact) skips the spawn tick (first tick one frame after the spawn); per-target energy (EnergyGainInitial on each target's first hit, EnergyGain after) is a Ticks-area energy rule for any area declaring EnergyGainInitial/EnergyGainTotal.",
        "Strikes (trap objects): a generic 'armed trap' rule - ActivationTime, EnterRadius + SpellCollisionRadius on pre-move poses, all enemies inside at the spring tick get DebuffType + EnergyGain each - would replace the BearTrap script body.",
        "Vitals: the Support stat counts Jumong's effective self heal (mark consumption); 74 Support rises without a kit heal need a non-kit source (equipment) in the host's stat model.",
        "Gate tooling: a shared v409 replay-world helper (same request as Blossom/Pestilus).",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>(); int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(';');
            var keys = T.C.Keys.Where(k => prefixes.Any(p => k.StartsWith(p + "|", StringComparison.Ordinal))).Distinct().ToList();
            GateEvidence.Row(keys);
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string st = n == 0 ? row[2] + ", no v409 checks" : (100.0 * p2 / n >= 95 ? row[2] + ", gated" : row[2] + ", partial");
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", st }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(26) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        foreach (var kv in T.C) Out.WriteLine("  check " + kv.Key + " " + kv.Value[1] + "/" + kv.Value[0]);
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = JumongKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(JumongKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Jumong kit scripts (dataserver/Kits/Jumong; retail folder Characters\\Seeker) replay-seeded against every installed v409 recording with a Seeker (no v410 recording has one; v409 gameplay = v410, only SharedSeason* types differ). Replays decoded with dataserver/data/v409 (NetworkStructure.bin + Gameplay.go.bin); constants from the v410 retail catalog. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; hits use the recorded removal Target, or the component's own contact for silent removals (HuntingArrow) and carrying flights (DragonSlayer)." },
            { "summary", new Dictionary<string, object> { { "byVersion", GateEvidence.Summary() }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "releases", Releases }, { "castObjectSpawns", CastObjectSpawns }, { "ownedSpawns", OwnedSpawns }, { "ownedRemovals", Removals }, { "silentRemovals", SilentRemovals },
            { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table },
            { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] } }).ToList() },
            { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "note", r[2] } }).ToList() },
            { "checks", T.Json() }, { "distributions", dist }, { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes (they count in allAttributed, not in the kit table). recall:* rows count recorded Jumong-owned buff spawns explained by a prediction on the same tick." } };
        Out.WriteLine(GateEvidence.Line());
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        Out.WriteLine("releases: " + string.Join(", ", Releases.Select(kv => kv.Key + " " + kv.Value)));
        Out.WriteLine("cast objects: " + string.Join(", ", CastObjectSpawns.Select(kv => kv.Key + " " + kv.Value)));
        foreach (var kv in OwnedSpawns) Out.WriteLine("spawn " + kv.Key + " " + kv.Value);
        foreach (var kv in Removals) Out.WriteLine("removal " + kv.Key + " " + kv.Value);
        foreach (var kv in SilentRemovals) Out.WriteLine("silent " + kv.Key + " " + kv.Value);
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
    // ------------------------------------------------------------ trace (JUMONG_TRACE=<recording>:<from>-<to>)
    static readonly string TraceRec; static readonly int TraceFrom, TraceTo;
    static JumongGate()
    {
        var v = Environment.GetEnvironmentVariable("JUMONG_TRACE"); if (string.IsNullOrEmpty(v)) return;
        var p = v.Split(':'); TraceRec = p[0]; var r = p[1].Split('-'); TraceFrom = int.Parse(r[0]); TraceTo = int.Parse(r[1]);
    }
    static void Trace(ReplayTick t, HashSet<EntityId> jumong, Dictionary<EntityId, Char> chars, Dictionary<EntityId, EntityId> owned, Dictionary<EntityState, RemovedEntity> removedBy, Ctx ctx)
    {
        foreach (var e in t.Spawned) { EntityId ch; if (!owned.TryGetValue(Id(e), out ch)) continue; Out.WriteLine("  t" + t.Number + " ms" + t.Ms + " +" + e.TypeName + " " + Id(e) + " tgt=" + Ref(e, "Target") + " pos=" + (Vec(e, "Position") ?? Vec(e, "StartPosition")) + " dur=" + F(e, "Duration", -1) + " sf=" + F(e, "SlowFactor", -1)); }
        foreach (var kv in removedBy) { if (!owned.ContainsKey(Id(kv.Key))) continue; Out.WriteLine("  t" + t.Number + " -" + kv.Key.TypeName + " " + Id(kv.Key) + " [" + string.Join(",", kv.Value.Record.Fields.Select(f => (f.Name ?? f.Hash.ToString()) + "=" + f.Value)) + "]"); }
        foreach (var a in jumong) { Char c; if (chars.TryGetValue(a, out c)) Out.WriteLine("  t" + t.Number + " J " + a + " pos " + CurrentPos(c) + " en " + F(c.E, "Energy", -1) + " dmg " + F(c.E, "Damage", -1) + " sup " + F(c.E, "Support", -1) + " hp " + F(c.E, "Health", -1)); }
        foreach (var c in chars.Values) if (!jumong.Contains(c.Id) && c.HasPos) Out.WriteLine("  t" + t.Number + "   " + c.Id + " " + c.E.TypeName + " team " + c.Team + " pos " + CurrentPos(c) + " hp " + F(c.E, "Health", -1));
        foreach (var e in ctx.Effects) if ((int)e.Kind != -1) Out.WriteLine("  t" + t.Number + " EFFECT " + e);
    }
}
