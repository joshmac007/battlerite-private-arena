// PearlGate.exe [gameRoot] [out.json|-] [--replays a,b] [--replays-dir <dir>[,<dir>]] [--variant name=value ...] [--data <v409 dir>]
// 2026-11-30: reads every v409 AND v410 recording with the champion (v410 with the retail schema NetworkSchema.Default) plus any
// --replays-dir folder (e.g. a friend's recordings of the same matches: a recording of a match already counted replaces it only when its
// client played this champion, otherwise it is dropped; Kits/Tools/GateEvidence.cs). Report summary.byVersion = v409 / v410 / combined.
// Statements below that say "no v410 recording" predate this; the v410 evidence notes are in the report findings and dataserver/README.md.
// Replay-seeded gate for the Pearl kit scripts (Kits/Pearl/PearlKit.cs; retail folder Characters\Inquisitor). Pearl has no v410 recording:
// the evidence is the v409 recordings (installed ClientReplays + Old\409\ClientReplays) decoded with the v409 schema in dataserver/data/v409
// (NetworkStructure.bin + Gameplay.go.bin). v409 -> v410 changes only SharedSeason* types (Data host - v409 round trip.json), so the v410 retail
// catalog supplies the constants. Same host model as BlossomGate: the gate mirrors the recorded world tick by tick, creates a KitObject for every
// Pearl-owned object a script drives (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like
// MatchSim would, and compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : predicted Damage by Pearl vs her Damage stat rise
//   energy   : predicted EnergyGain vs her Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted effective heals (min(amount, MaxRecoveryHealth - Health)) vs her Support stat rise
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, knockback TargetPosition) vs recorded Pearl-owned buff spawns
//   spawns   : predicted Spawn (OceanTide barrier) vs recorded owned spawns (type, position)
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
// Host events: projectile hits = recorded removal Target; releases = AbilityCastCount steps attributed to CastingAbilityType.
// Report: outputs/Data host - Pearl kit gate.json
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
using DataHost.Kits.Pearl;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class PearlGate
{
    static TextWriter Out;
    static readonly string[] V409 = { "240402-051833", "240403-051412", "250714-051224", "250728-062729", "250811-052814" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;
    const int ReplacedPayload = 236468642, RangeEnd = -1913042087, WallPayload = -659385717;
    const string Champion = "Inquisitor";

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
        if (!pass && detail != null) { detail = Rec + " " + detail; List<string> l; if (!Fails.TryGetValue(obj + "|" + check, out l)) Fails[obj + "|" + check] = l = new List<string>(); if (l.Count < 15) l.Add(detail); }
    }
    static readonly SortedDictionary<string, List<double>> Dist = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
    static void Measure(string k, double v) { List<double> l; if (!Dist.TryGetValue(k, out l)) Dist[k] = l = new List<double>(); l.Add(v); }
    static readonly SortedDictionary<string, int> Releases = new SortedDictionary<string, int>(StringComparer.Ordinal);
    static readonly SortedDictionary<string, int> CastObjectSpawns = new SortedDictionary<string, int>(StringComparer.Ordinal);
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
        public int PierceSeen;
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
        { var tr = Environment.GetEnvironmentVariable("PEARL_TRACE"); if (!string.IsNullOrEmpty(tr)) { var a = tr.Split(':'); var b = a[1].Split('-'); TraceRec = a[0]; TraceFrom = int.Parse(b[0]); TraceTo = int.Parse(b[1]); } }
        string dataDir = null; for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--data") dataDir = args[i + 1];
        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        if (dataDir == null) dataDir = Path.GetFullPath(Path.Combine(exeDir, @"..\data\v409"));
        if (!File.Exists(Path.Combine(dataDir, "NetworkStructure.bin"))) dataDir = Path.Combine(root, @"Old\409");
        string repo = Path.GetFullPath(Path.Combine(exeDir, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--replays-dir" || args[i - 1] == "--variant" || args[i - 1] == "--data"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Pearl kit gate.json");

        if (args.Contains("--sweep")) Sweep(args, root, replays);
        var schema = NetworkSchema.LoadClient(dataDir, new NetworkSchemaOptions { GameplayVersion = 409 });
        Out.WriteLine("v409 schema " + schema.NumTypes + " types from " + dataDir);
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        PearlKit.Install(cat);
        PearlKit.ApplyOwnModifiers = true;   // the gate runs scripts without the host, so the kit applies its own damage/heal multipliers
        var D = PearlKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(PearlData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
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
            var chars = new Dictionary<EntityId, Char>(); var pearl = new HashSet<EntityId>();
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
                        if (e.TypeName == Champion) pearl.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (pearl.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null) continue;   // every champion (enemy rites: Dehydration)
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                // releases: AbilityCastCount steps on Pearl (spec R2), attributed to CastingAbilityType
                foreach (var b in pearl)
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
                    if (pearl.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (abilityCast.ContainsValue(e.TypeId)) Inc(CastObjectSpawns, e.TypeName + (KitRegistry.Get(e.TypeId) != null ? " (scripted)" : ""));
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;
                foreach (var e in spawnedOwned) Inc(OwnedSpawns, e.TypeName);
                foreach (var kv in removedBy) if (owned.ContainsKey(Id(kv.Key))) Inc(RemovalCensus, kv.Key.TypeName + " [" + string.Join(",", kv.Value.Record.Fields.Select(f => f.Name ?? f.Hash.ToString())) + "]");

                foreach (var e in t.Updated)
                {
                    Live lu; if (!live.TryGetValue(e, out lu) || lu.O == null) continue;
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e);
                }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // 1. OnTick for objects live before this tick
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                // 2a. BubbleShieldSingleTarget is a server-only object (never networked): the host creates it at the release; the gate creates it on the
                //     tick the BubbleShield buff appears, with the SingleTarget's picked target (the buff's Target) as the host input.
                foreach (var e in spawnedBuffs.Where(x => x.TypeName == "BubbleShield").ToList())
                {
                    var stt = cat.Find("BubbleShieldSingleTarget"); var stS = stt != null ? KitRegistry.Get(stt.Id) : null; if (stS == null) continue;
                    var champ = owned[Id(e)]; Char oc; chars.TryGetValue(champ, out oc);
                    var ko = new KitObject { Type = stt, Id = new EntityId(0, 0), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = oc != null ? oc.Team : 0, SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(stt) };
                    ctx.Effects.Add(new KitEffect { Kind = (KitEffectKind)(-1), Note = "BubbleShieldSingleTarget" }); stS.OnSpawn(ctx, ko); objects++;
                }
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
                    if (l.P == null || l.P.Removed) continue;
                    l.P.Tick(ctx);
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
                    if (l.P != null) ScoreFlight(l, rem, t, chars, tid);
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
                    if (l.O != null) { ctx.Effects.Add(Marker(l)); var why = Reason(kv.Value.Record); if (why == KitRemoveReason.Expired && l.O.Type.Is("Trance")) why = KitRemoveReason.Triggered; l.S.OnRemoved(ctx, l.O, why); }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                if (DiagBarrier) foreach (var e in spawnedBuffs) if (e.TypeName == "TastyFishBuff")
                {
                    var tg = Ref(e, "Target"); Char tc; if (tg == null || !chars.TryGetValue(tg.Value, out tc)) continue;
                    foreach (var f in removedBy.Keys.Where(x => x.TypeName == "TastyFishObject").Select(x => new { O = new { SpawnMillis = 0, State = new Func<StateBag>(() => { var sb = new StateBag(); Seed(sb, "Position", x); return sb; })() } }))
                        Out.WriteLine("FISH " + rn + " t" + t.Number + " age " + (t.Ms - f.O.SpawnMillis) + (pearl.Contains(tc.Id) ? " self" : " ally") + " dPre " + V2.Dist(tc.Pos, f.O.State.Vec("Position")).ToString("0.00") + " dPost " + V2.Dist(CurrentPos(tc), f.O.State.Vec("Position")).ToString("0.00") + " r " + tc.Radius);
                }
                if (DiagBarrier) foreach (var e in spawnedBuffs) if (e.TypeName == "Knockback" || e.TypeName.EndsWith("Gravity"))
                {
                    var tg = Ref(e, "Target"); Char tc; if (tg == null || !chars.TryGetValue(tg.Value, out tc)) continue;
                    var p0 = CurrentPos(tc); var pre = tc.Pos; var tp = Vec(e, "TargetPosition");
                    foreach (var b in D.Barriers.Values.Concat(live.Values.Where(x => x.O != null && x.Type == "UnstableBubbleArea").Select(x => x.O)))
                    {
                        var c0 = b.State.Vec("Position");
                        Out.WriteLine("BAR " + rn + " t" + t.Number + " " + e.TypeName + " " + b.Type.Name + " age " + (t.Ms - b.SpawnMillis) + " team " + (tc.Team == b.Team ? "ally" : "enemy") + (pearl.Contains(tc.Id) ? "(self)" : "") + " dPre " + V2.Dist(pre, c0).ToString("0.00") + " dPost " + V2.Dist(p0, c0).ToString("0.00")
                            + (tp.HasValue ? " |TP-C| " + V2.Dist(tp.Value, c0).ToString("0.00") + " |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00") : "") + " dur " + F(e, "Duration", -1).ToString("0.000") + " r " + tc.Radius);
                    }
                }
                if (TraceRec == rn && t.Number >= TraceFrom && t.Number <= TraceTo) Trace(t, chars, pearl, owned);
                // 5. compare
                Compare(ctx, t, pearl, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
            Out.WriteLine(rn + ": Inquisitor " + string.Join(",", pearl) + " ticks " + ticks + " releases " + releases + " scripted objects " + objects + (map == null ? " (no map)" : ""));
            if (pearl.Count > 0) GateEvidence.Used(file, GateEvidence.Version);
            if (pearl.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "folder", Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))) + "\\" + Path.GetFileName(Path.GetDirectoryName(file)) }, { "gameplayVersion", hdr.GameplayVersion }, { "matchType", hdr.MatchType }, { "inquisitor", pearl.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "releases", releases }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    static bool DiagBarrier = Environment.GetEnvironmentVariable("PEARL_DIAG_BAR") == "1";
    static string TraceRec = null; static int TraceFrom, TraceTo;
    /// <summary>--sweep: before the main run, re-run this gate once per measured switch with the alternative value(s) (bool: flipped; float: the
    /// listed alternatives) and record each run's kit-table rate; the report lists them under switchAlternatives.</summary>
    static readonly Dictionary<string, object> SwitchAlternatives = new Dictionary<string, object>();
    static readonly Dictionary<string, float[]> FloatAlternatives = new Dictionary<string, float[]> {
        { "ChargedKnockbackMode", new[] { 1f } }, { "FountainPick", new[] { 1f } }, { "EnergyRounding", new[] { 0f, 2f } },
        { "DiveLandFrames", new[] { -1f, 1f } }, { "BarrierPushOffset", new[] { 0f, 0.034f } } };
    static void Sweep(string[] args, string root, string[] replays)
    {
        string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
        foreach (var f in typeof(PearlKit.Measured).GetFields())
        {
            var alts = f.FieldType == typeof(bool) ? new[] { ((bool)f.GetValue(null)) ? "0" : "1" } : (FloatAlternatives.ContainsKey(f.Name) ? FloatAlternatives[f.Name].Select(x => x.ToString(Inv)).ToArray() : new string[0]);
            var res = new Dictionary<string, object>();
            foreach (var a in alts)
            {
                string tmp = Path.Combine(Path.GetTempPath(), "PearlGate-sweep-" + f.Name + "-" + a + ".json");
                object rate = null;
                for (int attempt = 0; attempt < 4 && rate == null; attempt++)
                {
                    var psi = new System.Diagnostics.ProcessStartInfo(exe, "\"" + root + "\" \"" + tmp + "\" --replays " + string.Join(",", replays) + " --variant " + f.Name + "=" + a) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                    using (var pr = System.Diagnostics.Process.Start(psi)) { pr.StandardOutput.ReadToEnd(); pr.WaitForExit(); if (pr.ExitCode != 0) { System.Threading.Thread.Sleep(2000); continue; } }
                    try { var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; var rep = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(tmp)); var sum = (Dictionary<string, object>)rep["summary"]; rate = new Dictionary<string, object> { { "kitTableRate", sum["kitTableRate"] }, { "kitTablePass", sum["kitTablePass"] }, { "kitTableChecks", sum["kitTableChecks"] }, { "allAttributedRate", sum["allAttributedRate"] } }; File.Delete(tmp); }
                    catch { }
                }
                res[a] = rate;
                Out.WriteLine("sweep " + f.Name + "=" + a + ": " + (rate == null ? "failed" : ((Dictionary<string, object>)rate)["kitTableRate"] + "%"));
            }
            SwitchAlternatives[f.Name] = new Dictionary<string, object> { { "default", f.GetValue(null) }, { "alternatives", res } };
        }
    }
    /// <summary>PEARL_TRACE=replay:from-to prints every spawn / removal / champion stat change in that tick range (research aid).</summary>
    static void Trace(ReplayTick t, Dictionary<EntityId, Char> chars, HashSet<EntityId> pearl, Dictionary<EntityId, EntityId> owned)
    {
        Func<EntityState, string> pos = e => { var m = e.Movement; if (m != null && m.HasPosition) return m.Position.ToString(); var v = Vec(e, "Position") ?? Vec(e, "StartPosition"); return v.HasValue ? v.Value.ToString() : "-"; };
        foreach (var e in t.Spawned)
        {
            if (e.Has("Health") && e.Has("MaxHealth")) continue;
            var o = Ref(e, "Owner"); var tg = Ref(e, "Target");
            Out.WriteLine("T t" + t.Number + " ms" + t.Ms + " +" + e.TypeName + " " + Id(e) + " own=" + o + " tgt=" + tg + " pos=" + pos(e) + " tp=" + Vec(e, "TargetPosition") + " dir=" + Vec(e, "Direction") + " dur=" + F(e, "Duration", double.NaN) + (owned.ContainsKey(Id(e)) ? " [pearl]" : ""));
        }
        foreach (var r in t.Removed) if (r.Final != null && !(r.Final.Has("Health") && r.Final.Has("MaxHealth"))) Out.WriteLine("T t" + t.Number + " -" + r.Final.TypeName + " " + Id(r.Final) + " [" + string.Join(",", r.Record.Fields.Select(f => (f.Name ?? f.Hash.ToString()) + "=" + f.Value)) + "]");
        foreach (var c in chars.Values)
        {
            if (!(t.Updated.Contains(c.E))) continue;
            double h = F(c.E, "Health", c.Health) - c.Health, dm = F(c.E, "Damage", c.DmgPrev) - c.DmgPrev;
            if (Math.Abs(h) > 0.01 || dm > 0.01 || pearl.Contains(c.Id) && (Math.Abs(F(c.E, "Energy", 0)) > 0 && false))
                Out.WriteLine("T t" + t.Number + " ~" + c.E.TypeName + " " + c.Id + " team" + c.Team + " dHealth " + h.ToString("0.##") + " dDamage " + dm.ToString("0.##") + " pos " + CurrentPos(c) + " supp " + F(c.E, "Support", 0) + " en " + F(c.E, "Energy", 0));
        }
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
        var f = typeof(PearlKit.Measured).GetField(p[0]); if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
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
    static readonly HashSet<string> NotPredicted = new HashSet<string>(StringComparer.Ordinal) { "Instinct", "InstinctRecast", "Surprise", "ForceOfNatureChannel", "ForceOfNatureLeap", "GustBuff",
        "HealingWaveChannel", "Dive", "TidalWaveTrance", "JawsRecastBuff", "RecastBuff", "BubbleShieldSingleTarget", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell", "VoiceOverEffectEvent" };
    static readonly HashSet<string> SpawnRecall = new HashSet<string>(StringComparer.Ordinal) { "TsunamiProjectile", "TastyFishObject", "HealingFountainWave" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> pearl, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, PearlData D, Dictionary<EntityState, Live> live)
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

        foreach (var a in pearl)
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
                if (ef.Kind == KitEffectKind.Energy && ef.Note == "ScaleByHealed" && ef.Duration > 0)
                {
                    var srcObj = ef.Cause;
                    var heal = effList.FirstOrDefault(h => h.kv.Value.Kind == KitEffectKind.Heal && h.kv.Value.Cause == srcObj);
                    double healed = heal != null ? healEff[heal.i] : ef.Duration;
                    double raw = ef.Amount * healed / ef.Duration; int mode = (int)PearlKit.Measured.EnergyRounding;
                    ef.Amount = (float)(mode == 1 ? Math.Floor(raw + 0.5 + 1e-6) : mode == 2 ? Math.Ceiling(raw - 1e-6) : Math.Floor(raw + 1e-6));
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
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " " + a + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + "->" + kv.Value.Target + "(" + CharType(chars, kv.Value.Target) + "):" + kv.Value.Amount.ToString("0.###") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " " + a + " dEnergy " + de.ToString("0.##") + " predicted " + pe + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key + ":" + kv.Value.Amount)) + "]");
            }
            double ph = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Sum(kv => kv.Value.Duration);
            if (mine.Any(kv => kv.Value.Kind == KitEffectKind.Heal && kv.Value.Amount > 0) || dsu > 0.001)
            {
                var hc = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal && kv.Value.Amount > 0).Select(kv => kv.Key).Distinct().ToList();
                string hk = hc.Count == 0 ? "(none predicted)" : hc.Count == 1 ? hc[0] : "(mixed)";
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
                        var sp2 = new KnockbackSpec { Type = spec.Type, Def = spec.Def, From = spec.From, MoveFactor = spec.MoveFactor, Range = ef.Amount, Duration = ef.Duration, Influence = spec.MoveFactor == 0 ? 0 : spec.Influence, CanCastAbilities = spec.CanCastAbilities };
                        var hit = new KnockbackHit { TargetPos = p0, OwnerPos = p0 - ef.Direction, SourceCenter = p0 - ef.Direction, SourceDirection = ef.Direction, OwnerAim = ef.Direction,
                            InputDirection = Vec(tk.E, "InputDirection") ?? default(Vector2), MovementSpeed = (float)F(tk.E, "MovementSpeed", 0) };
                        Vector2 kdir; float kdur; KnockbackRules.Plan(sp2, hit, out want, out kdur, out kdir);
                    }
                    Measure(kv.Key + " knockback TargetPosition error without input influence (m)", V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount));
                    double err = V2.Dist(tp.Value, want); Measure(kv.Key + " knockback TargetPosition error (m)", err);
                    Measure(kv.Key + " knockback |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    if (DiagFon)
                    {
                        var lp = live.Values.FirstOrDefault(x => x.O != null && x.O.Id == ef.Cause); Char oc; chars.TryGetValue(ef.Source, out oc);
                        var dv = tp.Value - p0; float along = dv.X * ef.Direction.X + dv.Y * ef.Direction.Y;
                        Out.WriteLine("KB " + kv.Key + " t" + t.Number + " age " + (lp != null ? (t.Ms - lp.O.SpawnMillis).ToString() : "?") + " travel " + (lp != null && lp.P != null ? V2.Dist(lp.P.Position, lp.P.StartPosition).ToString("0.00") : "?")
                            + " ownerDist " + (oc != null ? V2.Dist(CurrentPos(oc), p0).ToString("0.00") : "?") + " along " + along.ToString("0.00") + " |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00") + " dur " + F(m, "Duration", -1) + " input " + (Vec(tk.E, "InputDirection") ?? default(Vector2)));
                    }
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
            var m = spawnedOwned.Where(e => !usedS.Contains(e) && e.TypeId == ef.TypeId && owned[Id(e)] == ef.Source)
                .OrderBy(e => { var q = SeenField(e, "StartPosition") ? Vec(e, "StartPosition") : Vec(e, "Position"); return q.HasValue ? V2.Dist(q.Value, ef.Position) : 99f; }).FirstOrDefault();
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
    static bool DiagFon = Environment.GetEnvironmentVariable("PEARL_DIAG_KB") == "1";
    static Dictionary<EntityId, List<KitBuffView>> DiagBuffs; static RetailCatalog DiagCat;
    static string BuffNames(EntityId id) { List<KitBuffView> l; if (DiagBuffs == null || !DiagBuffs.TryGetValue(id, out l) || l.Count == 0) return ""; return "{" + string.Join(",", l.Select(b => Name(DiagCat, b.TypeId))) + "}"; }
    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefixes (';')
        new[]{"VolatileWaterHeavy","Projectile","script","flight = Projectile; enemy hit Damage 15 + EnergyGain 7 (characters); RipplingWaters +3 after crossing a barrier","VolatileWaterHeavy"},
        new[]{"VolatileWaterCharged","Projectile","script","charged M1: Damage 22 + EnergyGain 7, Silence 1 s (SoakingWet 1.4), knockback along Direction; SplashDamage","VolatileWaterCharged;recall:Silence"},
        new[]{"TsunamiProjectile","Projectile","script","Tsunami rite projectile: Damage 12","TsunamiProjectile;recall:spawn TsunamiProjectile"},
        new[]{"HealingWave","Projectile","script","AOEProjectile (3 per HealingWaveChannel): landing heals HealAmount 7; EnergyGain 2 x healed/7","HealingWave"},
        new[]{"HealingFountainWave","Projectile","script","Fountain rite wave: HealAmount 2 (not on Pearl)","HealingFountainWave;recall:spawn HealingFountainWave"},
        new[]{"BubbleShieldSingleTarget","Effects","script","SingleTarget: Target gets BubbleShield (ShieldAmount 26, 2.5 s)","BubbleShieldSingleTarget;recall:BubbleShield"},
        new[]{"Dive","Movement","script","TravelBuff; landing: SpringWater heals 18 / self 6, Riptide Damage 10 + Immobilize 1.2, OceanTide barrier","Dive;recall:Immobilize;recall:spawn OceanSageWaterBarrierArea"},
        new[]{"BubbleBarrierArea","Effects","script","barrier (4 s): radius 0.1 -> 1.6 over 0.15 s; touched characters/objects pushed out once (1.8 m x growth factor), enemies Gravity; TastyFish spawn","BubbleBarrierArea;recall:BubbleBarrierGravity;recall:WaterWalkGradualHaste"},
        new[]{"OceanSageWaterBarrierArea","Effects","script","OceanSage / OceanTide / SeaBubble barrier (RadiusEnd 1.1, KnockbackRange 1.3): same script; created by the cast pipeline","OceanSageWaterBarrierArea"},
        new[]{"UnstableBubbleArea","Effects","script","EX barrier: same growth push (RadiusEnd 2 over 0.3 s, KnockbackRange 3.6) + Gravity; pop at 1 s: Damage 26 + knockback","UnstableBubbleArea;recall:UnstableBubbleGravity"},
        new[]{"TastyFishObject","Effects","script","TastyFish rite: spawned at the barrier centre; first allied champion touching it: TastyFishBuff (DamageFactor 0.2, 4 s) + Healing 10","TastyFishObject;recall:TastyFishBuff"},
        new[]{"TidalWaveTrance","Effects","script","counter: trigger Damage 15 + knockback 3.5/0.3 within Radius 2, EnergyGain 7, self Healing 12","TidalWaveTrance"},
        new[]{"JawsArea","Strikes","script","ultimate area: swallows enemies within Radius 2.6 (JawsSwallowedDebuff)","JawsArea;recall:JawsSwallowedDebuff"},
        new[]{"JawsSwallowedDebuff","Movement","script","TravelBuff on the victim: landing Damage 20; TerrorOfTheDeep Slow 0.33 / 2.5 s","JawsSwallowedDebuff;recall:Slow"},
    };
    static readonly string[][] RiteTable = {
        new[]{"SoakingWetUpgrade","script","VolatileWaterScript: charged Silence SoakingWetSilenceDuration"},
        new[]{"RipplingWatersUpgrade","script","VolatileWaterScript: +BonusDamage after crossing a Pearl barrier"},
        new[]{"SplashDamageUpgrade","script","VolatileWaterScript: charged hit damages enemies within SplashDamageRadius"},
        new[]{"FountainUpgrade","script","HealingFountainWave (HealingWaveScript)"},
        new[]{"SpringWaterUpgrade","script","DiveScript: AreaHealing / SelfHealing at the landing"},
        new[]{"RiptideUpgrade","script","DiveScript: Damage + Immobilize at the landing"},
        new[]{"OceanTideUpgrade","script","DiveScript: OceanSageWaterBarrierArea at the landing"},
        new[]{"TsunamiUpgrade","script","TidalWaveScript: TsunamiProjectile"},
        new[]{"TerrorOfTheDeepUpgrade","script","JawsSwallowedScript: Slow at the landing"},
    };
    static readonly string[][] OtherObjects = {
        new[]{"Inquisitor","champion","Pearl (ledger 44962063)"},
        new[]{"VolatileWaterAbility, VolatileWaterChargedAbility, OverflowAbility, HealingWaveAbility, BubbleShieldAbility, DiveAbility, BubbleBarrierAbility, UnstableBubbleAbility, TidalWaveAbility, JawsAbility, JawsRecastAbility, OceanSageRecastAbility","Cast","ability rows: release timing / energy / cooldown by the Cast library; not kit scripts"},
        new[]{"BubbleBarrierThrow, UnstableBubbleThrow, Jaws","Strikes","Throw component (landing creates the area)"},
        new[]{"HealingWaveChannel","Effects","channel ticks (TickCount 3, TickOnImpact) spawn HealingWave: not scored"},
        new[]{"Overflow, ChargedWaterStaffBuff","(none)","EX M1 / passive charge (champion components)"},
    };
    static readonly List<string> Findings = new List<string> {
        "Pearl's retail folder is Characters\\Inquisitor (champion type Inquisitor 44962063 = ledger id). No v410 recording has an Inquisitor; 5 v409 recordings do (240402-051833, 240403-051412, 250714-051224, 250728-062729, 250811-052814; 1,370 AbilityCastCount releases). They decode with dataserver/data/v409; the v410 RetailCatalog supplies the constants.",
        "Volatile Water: VolatileWaterHeavy Damage 15 + EnergyGain 7 (characters); VolatileWaterCharged Damage 22 + EnergyGain 7 + Silence DebuffDuration 1 (SoakingWet 1.4) + knockback KnockbackRange 0.6 / KnockbackDuration 0.12 along Direction (0.012 m median with input influence; KnockbackDistanceMultiplier / MinDistanceKnockback do not change the distance in these replays). The holder's TastyFishBuff raises damage on characters by DamageFactor 0.2 (15 -> 18, 22 -> 26.4, Tsunami 12 -> 14.4); RiteOf* objects take plain damage.",
        "Healing Wave: each HealingWave (3 per channel) lands on the host's removal and heals only the nearest ally (Pearl included) within Radius 1.6 + SpellCollisionRadius of TargetPosition for HealAmount 7; energy = round(EnergyGain 2 x effective heal / heal after receiver reductions). Fountain: a landing that healed someone spawns a HealingFountainWave at TargetPosition aimed at the nearest other allied champion (Pearl included, the healed ally excluded) within FountainRadius 5 + SpellCollisionRadius (259/270, positions 259/259); it heals 2 to the nearest ally (Pearl included, despite AllowSelfCast False) and gives no energy.",
        "Receiver healing reductions are additive: buffs with a HealingReduction constant (Penitence 0.25: 2 -> 1.5), Lucie's ToxicBoltDebuff when its owner has WeakeningToxic (0.2: 7 -> 5.6, 2 -> 1.6), Oldur's SandsOfTimeBuff with Dehydration.",
        "Bubble Shield: BubbleShieldSingleTarget is never networked; its target gets BubbleShield (ShieldAmount 26, Duration 2.5) on the release (28/28). Absorbed shield damage is credited to Pearl's Support stat (+26 / +23 rises; host Vitals rule, not scored).",
        "Dive: SpringWater (SelfHealing 6, AreaHealing 18 within Radius 2.5 + SpellCollisionRadius) lands at age PreWaitTime 0.4 + Duration 0.5, 12 ticks before the Dive buff's removal (PostWaitTime 0.4): 85/88. Riptide / OceanTide were not equipped in these replays.",
        "Bubble Barrier (BubbleBarrierArea, OceanSageWaterBarrierArea, UnstableBubbleArea): the radius grows linearly RadiusStart 0.1 -> RadiusEnd over SizeIncreaseTimer (0.15 s; Unstable 0.3 s). While growing, every character or Living object it touches (post-move pose within radius + SpellCollisionRadius; allies and Pearl too) is pushed out from the centre once: distance KnockbackRange x f, Duration KnockbackDuration x f floored to 0.01 s, f = 1 - (1 - MinFactor) x (age - 0.05 s) / SizeIncreaseTimer (BubbleBarrier 1.94/1.64/1.33/1.03 m and 0.27/0.22/0.18/0.14 s at ages 34/68/102/135 ms; OceanSage 1.40/1.18/0.96 m). The push has no input influence (KnockbackMoveFactor 0; TargetPosition 0.014 m median). Enemy characters get BuffType Gravity (Duration 0) while inside: with the push, or on the next tick's pre-move pose for edge contacts after growth; it is re-applied after leaving RadiusRemove.",
        "Tasty Fish: BubbleBarrierArea / UnstableBubbleArea spawn a TastyFishObject at their centre (86/86). The first allied champion whose pre-move pose is within SpellCollisionRadius + the fish's state Radius 0.6 picks it up, unless it is displaced (Dive, FrogLeap, Knockback): TastyFishBuff (4 s) + Healing 10 (Pearl too; Healing2 8 unused): 60/60 buffs, 35/35 heals.",
        "Tidal Wave: TidalWaveTrance is removed without payload when it negates a hit (the negated projectile's removal carries Negated + the trance id); Duration / two hash payloads are expiry / cancel. Trigger: enemies within Radius 2 (Tsunami x RadiusModifier 0.9) take Damage 15 + knockback 3.5 / 0.3 away from Pearl (Influence 0.25), Pearl gains EnergyGain 7 and heals Healing 12 (16/16). Tsunami: one TsunamiProjectile per enemy champion within the projectile's Range 7.6 (fired at 1.8-5.8 m, not at 7.5-10 m), from Pearl + SpawnOffset 0.3 along the direction to the enemy (18/18 positions).",
        "Jaws of the Deep: JawsArea swallows enemies within Jaws Radius 2.6 (JawsSwallowedDebuff); the debuff's removal deals Damage 20 (2/2). Only 13 casts / 1 swallow in the evidence.",
        "Unscored: OceanSageWaterBarrierArea spawns come from the OceanSage recast (OceanSageRecastAbility -> BubbleBarrierThrow; cast pipeline), Overflow / ChargedWaterStaffBuff (EX charge) are champion components; '(none predicted)' damage rises of 0.6-3.6 are arena item effects (ArenaInventoryManagerBuff rounds), energy rises of 7/25 at warm-up and round start are dummy hits / round resets.",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Movement/KnockbackRules: KnockbackSpec.InputOffset ignores MoveFactor; carriers with KnockbackMoveFactor 0 (BubbleBarrierArea, OceanSageWaterBarrierArea, UnstableBubbleArea) have no input influence (0.014 m median without, 0.66 m with). The gate passes Influence 0 when MoveFactor == 0.",
        "Movement/KnockbackRules: a 'growth-scaled push' rule for AreaObjects with RadiusStart/RadiusEnd/SizeIncreaseTimer/MinFactor (distance and Duration x f, Duration floored to 0.01 s); PearlKit BarrierScript does it by hand.",
        "Strikes/AOEProjectile: the 'nearest ally within Radius + SpellCollisionRadius of TargetPosition' rule (Nourish, HealingPotion, HealingWave) and energy = round(EnergyGain x effective heal / heal) belong in one shared AOEProjectile landing rule; three kits copy it.",
        "Effects/Vitals: healing fold with additive receiver reductions (HealingReduction constant buffs, WeakeningToxic, Dehydration) and outgoing damage factors (TastyFishBuff DamageFactor on characters only); Blossom and Pearl each copy it.",
        "Vitals: shield absorption credits the shield owner's Support stat (BubbleShield +26); hosts need that for Support parity.",
        "Host/Cast: SingleTarget objects are server-only (BubbleShieldSingleTarget never appears in replays); hosts must create them at the release and call OnSpawn with the picked target in KitObject.Target.",
        "Host contract: Trance removals without payload after a negated hit should reach OnRemoved as KitRemoveReason.Triggered (the gate maps them); an OnNegated call on the trance would be the cleaner hook.",
        "Gate tooling: the shared v409 replay-world helper requested by the Blossom gate would remove ~400 copied lines here too.",
    };
    static readonly SortedDictionary<string, int> OwnedSpawns = new SortedDictionary<string, int>(StringComparer.Ordinal);
    static readonly SortedDictionary<string, int> RemovalCensus = new SortedDictionary<string, int>(StringComparer.Ordinal);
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
        var scripts = PearlKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(PearlKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Pearl kit scripts (dataserver/Kits/Pearl; retail folder Characters\\Inquisitor) replay-seeded against every v409 recording with an Inquisitor (no v410 recording has one; v409 gameplay = v410, only SharedSeason* types differ). Replays decoded with dataserver/data/v409 (NetworkStructure.bin + Gameplay.go.bin); constants from the v410 retail catalog. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed (pierce hits from the component); hits use the recorded removal Target." },
            { "summary", new Dictionary<string, object> { { "byVersion", GateEvidence.Summary() }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "releases", Releases }, { "castObjectSpawns", CastObjectSpawns }, { "ownedSpawns", OwnedSpawns }, { "removalPayloads", RemovalCensus },
            { "replays", replays }, { "measuredSwitches", measured }, { "switchAlternatives", SwitchAlternatives }, { "kitTable", table },
            { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] } }).ToList() },
            { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "note", r[2] } }).ToList() },
            { "checks", T.Json() }, { "distributions", dist }, { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes (they count in allAttributed, not in the kit table). recall:* rows count recorded Pearl-owned spawns explained by a prediction on the same tick." } };
        Out.WriteLine(GateEvidence.Line());
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        Out.WriteLine("releases: " + string.Join(", ", Releases.Select(kv => kv.Key + " " + kv.Value)));
        Out.WriteLine("cast objects: " + string.Join(", ", CastObjectSpawns.Select(kv => kv.Key + " " + kv.Value)));
        Out.WriteLine("owned spawns: " + string.Join(", ", OwnedSpawns.Select(kv => kv.Key + " " + kv.Value)));
        foreach (var kv in RemovalCensus) Out.WriteLine("  removal " + kv.Key + " " + kv.Value);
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
