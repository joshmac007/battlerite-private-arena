// EzmoGate.exe [gameRoot] [out.json|-] [--replays a,b] [--replays-dir <dir>[,<dir>]] [--variant name=value ...] [--data <v409 dir>]
// 2026-11-30: reads every v409 AND v410 recording with the champion (v410 with the retail schema NetworkSchema.Default) plus any
// --replays-dir folder (e.g. a friend's recordings of the same matches: a recording of a match already counted replaces it only when its
// client played this champion, otherwise it is dropped; Kits/Tools/GateEvidence.cs). Report summary.byVersion = v409 / v410 / combined.
// Statements below that say "no v410 recording" predate this; the v410 evidence notes are in the report findings and dataserver/README.md.
// Replay-seeded gate for the Ezmo kit scripts (Kits/Ezmo/EzmoKit.cs; retail folder Characters\Stormcaller, champion type Stormcaller 1377055301).
// Ezmo has no v410 recording: the evidence is the v409 recordings (installed ClientReplays + Old\409\ClientReplays) decoded with the v409 schema in
// dataserver/data/v409 (NetworkStructure.bin + Gameplay.go.bin). v409 -> v410 changes only SharedSeason* types (Data host - v409 round trip.json), so the
// v410 retail catalog supplies the constants. Same host model as BlossomGate (Kits/Blossom): the gate mirrors the recorded world tick by tick, creates a KitObject for
// every Ezmo-owned object a script drives (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like
// MatchSim would, and compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : predicted Damage by an Ezmo vs his Damage stat rise
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted Heal vs the receiver's Health rise (exact on quiet ticks, else consistency)
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, knockback TargetPosition) vs recorded Ezmo-owned buff spawns
//   spawns   : predicted Spawn (ArcaneFireDuplicate) vs recorded owned spawns (type, StartPosition, Direction)
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
// Host events: projectile hits = recorded removal Target; throws / areas land on their recorded removal (post-move poses);
// releases = AbilityCastCount steps attributed to CastingAbilityType. IKitWorld.Objects exposes the live kit objects (TomeOfDestruction).
// Report: outputs/Data host - Ezmo kit gate.json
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
using DataHost.Kits.Ezmo;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class EzmoGate
{
    static TextWriter Out;
    static readonly string[] V409 = { "240124-082340", "240402-050538", "250728-064341" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;
    const int ReplacedPayload = 236468642, RangeEnd = -1913042087, WallPayload = -659385717;
    const string Champion = "Stormcaller";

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
    sealed class Ctx : IKitContext, IKitWorld
    {
        public Dictionary<EntityState, Live> LiveObjs;
        public bool TryCharacter(EntityId id, out KitCharacterInfo info)
        {
            Char c; info = default(KitCharacterInfo); if (!Chars.TryGetValue(id, out c) || double.IsNaN(c.Health)) return false;
            info = new KitCharacterInfo { Id = id, TypeId = c.E.TypeId, Team = c.Team, Health = (float)c.Health, MaxHealth = (float)F(c.E, "MaxHealth", 0), MaxRecoveryHealth = (float)F(c.E, "MaxRecoveryHealth", 0), Shield = (float)F(c.E, "Shield", 0), Energy = (float)F(c.E, "Energy", 0), IsDead = c.Dead };
            return true;
        }
        public IEnumerable<KitObject> Objects(EntityId owner, EntityId target, int typeId)
        {
            if (LiveObjs == null) yield break;
            foreach (var l in LiveObjs.Values) { var o = l.O; if (o == null) continue; if (!owner.IsNone && o.Owner != owner) continue; if (!target.IsNone && o.Target != target) continue; if (typeId != 0 && o.Type.Id != typeId) continue; yield return o; }
        }
        public bool TryObject(EntityId id, out KitObject obj)
        {
            obj = null; if (LiveObjs == null) return false;
            foreach (var l in LiveObjs.Values) if (l.O != null && l.O.Id == id) { obj = l.O; return true; }
            // a character, wrapped with its synced aim state (AimDirection, AimLength): the Tome copy aims at the cursor point (change request: KitApi AimPointOf)
            Char c; if (!Chars.TryGetValue(id, out c)) return false;
            var s = new StateBag(); var ad = Vec(c.E, "AimDirection"); if (ad.HasValue) s["AimDirection"] = ad.Value; s["AimLength"] = (float)F(c.E, "AimLength", 0);
            var p = PostMove ? CurrentPos(c) : c.Pos; s["Position"] = p;
            RetailType ct; Cat.TryGet(c.E.TypeId, out ct);
            obj = new KitObject { Type = ct, Id = id, Owner = id, Team = c.Team, State = s }; return true;
        }
        public bool IsCountering(EntityId target, EntityId attacker, int sourceType) { return false; }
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
        string dataDir = null; for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--data") dataDir = args[i + 1];
        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        if (dataDir == null) dataDir = Path.GetFullPath(Path.Combine(exeDir, @"..\data\v409"));
        if (!File.Exists(Path.Combine(dataDir, "NetworkStructure.bin"))) dataDir = Path.Combine(root, @"Old\409");
        string repo = Path.GetFullPath(Path.Combine(exeDir, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--replays-dir" || args[i - 1] == "--variant" || args[i - 1] == "--data"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Ezmo kit gate.json");

        var schema = NetworkSchema.LoadClient(dataDir, new NetworkSchemaOptions { GameplayVersion = 409 });
        Out.WriteLine("v409 schema " + schema.NumTypes + " types from " + dataDir);
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        EzmoKit.Install(cat);
        var D = EzmoKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(EzmoData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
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
            var chars = new Dictionary<EntityId, Char>(); var ezmo = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs, LiveObjs = live }; DiagBuffs = buffs; DiagCat = cat;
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
                        if (e.TypeName == Champion) ezmo.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (ezmo.Count == 0) { Advance(chars, t); continue; }
                foreach (var a in ezmo) { Char ac; if (!chars.TryGetValue(a, out ac)) continue; var ad = Vec(ac.E, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) ctx.Aim[a] = V2.Norm(ad.Value); }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null) continue;   // every champion (enemy rites: Dehydration)
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                // releases: AbilityCastCount steps on each Ezmo (spec R2), attributed to CastingAbilityType
                foreach (var b in ezmo)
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
                    if (ezmo.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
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
                    l.O = ko; l.S = s; objects++; ObjById[ko.Id] = ko; if (l.P != null) ko.Component = l.P;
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
                    if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, Reason(kv.Value.Record)); }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, ezmo, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
            Out.WriteLine(rn + ": Stormcaller " + string.Join(",", ezmo) + " ticks " + ticks + " releases " + releases + " scripted objects " + objects + (map == null ? " (no map)" : ""));
            if (ezmo.Count > 0) GateEvidence.Used(file, GateEvidence.Version);
            if (ezmo.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "folder", Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))) + "\\" + Path.GetFileName(Path.GetDirectoryName(file)) }, { "gameplayVersion", hdr.GameplayVersion }, { "matchType", hdr.MatchType }, { "stormcaller", ezmo.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "releases", releases }, { "scriptedObjects", objects },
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
        var f = typeof(EzmoKit.Measured).GetField(p[0]); if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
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
    static readonly HashSet<string> NotPredicted = new HashSet<string>(StringComparer.Ordinal) { "ArcaneFireRecharge", "Displace", "DisplaceRecast", "DisplaceRecastBuff", "ArcaneBarrierBuff",
        "SiphonLifeChannel", "TomeOfDestruction", "ArcaneWard", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell",
        "VoiceOverEffectEvent", "ArenaInventoryManagerBuff" };
    static readonly HashSet<string> SpawnRecall = new HashSet<string>(StringComparer.Ordinal) { "ArcaneFireDuplicate" };

    static bool DiagEx = Environment.GetEnvironmentVariable("EZMO_DIAG_EX") == "1";
    static bool TruncatedDurations = Environment.GetEnvironmentVariable("EZMO_NO_TRUNC") != "1";
    static bool DiagDup = Environment.GetEnvironmentVariable("EZMO_DIAG_DUP") == "1";
    static readonly Dictionary<EntityId, KitObject> ObjById = new Dictionary<EntityId, KitObject>();
    static bool DiagKb = Environment.GetEnvironmentVariable("EZMO_DIAG_KB") == "1";
    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static Dictionary<EntityId, List<KitBuffView>> DiagBuffs; static RetailCatalog DiagCat;
    static string BuffNames(EntityId id) { List<KitBuffView> l; if (DiagBuffs == null || !DiagBuffs.TryGetValue(id, out l) || l.Count == 0) return ""; return "{" + string.Join(",", l.Select(b => Name(DiagCat, b.TypeId))) + "}"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> ezmo, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, EzmoData D, Dictionary<EntityState, Live> live)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.Dummy; };
        if (DiagEx)
        {
            foreach (var kv in effects) if (kv.Value.Kind == KitEffectKind.Damage && kv.Key.StartsWith("ArcaneFire")) Out.WriteLine("EX " + Rec + " t" + t.Number + " hit " + kv.Key + " " + kv.Value.Source + "->" + kv.Value.Target);
            foreach (var e in spawnedBuffs) if (e.TypeName.StartsWith("Exhaust") || e.TypeName == "GradualSlow") Out.WriteLine("EX " + Rec + " t" + t.Number + " +" + e.TypeName + " " + Id(e) + " " + Ref(e, "Owner") + "->" + Ref(e, "Target"));
            foreach (var kv in removedBy) if (kv.Key.TypeName.StartsWith("Exhaust") || kv.Key.TypeName == "GradualSlow") Out.WriteLine("EX " + Rec + " t" + t.Number + " -" + kv.Key.TypeName + " " + Id(kv.Key) + " payload " + string.Join(",", kv.Value.Record.Fields.Select(f => f.Name ?? f.Hash.ToString())));
        }
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };

        foreach (var a in ezmo)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0);
            var mineNow = effects.Where(x => x.Value.Source == a || (x.Value.Kind == KitEffectKind.Energy && x.Value.Target == a)).ToList();
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy;
            var mine = c.Pending.Concat(mineNow).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            // measured (Pestilus gate): hits on an ArenaDummy grant energy but do not raise the Damage stat
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " " + a + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + "->" + kv.Value.Target + "(" + CharType(chars, kv.Value.Target) + BuffNames(kv.Value.Target) + "):" + kv.Value.Amount.ToString("0.###") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " " + a + " dEnergy " + de.ToString("0.##") + " predicted " + pe + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key + ":" + kv.Value.Amount)) + "]");
            }
            c.Damage = dmg; c.Energy = en;
        }
        // heals on any character: Health rise this tick (Pestilus gate rule)
        foreach (var g in effects.Where(kv => kv.Value.Kind == KitEffectKind.Heal).GroupBy(kv => kv.Value.Target))
        {
            Char c; if (!chars.TryGetValue(g.Key, out c) || double.IsNaN(c.Health)) continue;
            if (!visible(g.Key)) { T.Add("(not visible to the recorder)|" + g.First().Key + " heal", true); continue; }
            double before = c.Health, after = F(c.E, "Health", before);
            double want = g.Sum(kv => kv.Value.Amount), rise = after - before;
            var causes = g.Select(kv => kv.Key).Distinct().ToList(); string ck = causes.Count == 1 ? causes[0] : "(mixed)";
            double maxH = F(c.E, "MaxHealth", double.NaN), recH = F(c.E, "MaxRecoveryHealth", double.NaN); if (!double.IsNaN(recH) && recH > 0 && !double.IsNaN(maxH)) maxH = Math.Min(maxH, recH);
            if (!double.IsNaN(maxH) && before >= maxH - 0.01) { T.Add("(target at full health)|" + ck + " heal", true); continue; }
            double room = double.IsNaN(maxH) ? want : Math.Min(want, maxH - before);
            bool exact = Math.Abs(rise - room) < Quant;
            bool noisy = rise < room - Quant;
            if (exact) Check(ck, "heal", true);
            else if (noisy) Check(ck, "heal(other changes this tick)", rise <= room + 30, "t" + t.Number + " health rise " + rise.ToString("0.##") + " predicted +" + want + " on " + g.Key);
            else Check(ck, "heal", false, "t" + t.Number + " health rise " + rise.ToString("0.##") + " predicted +" + want + " on " + g.Key);
        }

        // buffs: predicted ApplyBuff / Knockback vs recorded owned buff spawns
        var used = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Source) || !visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            { Char dc; if (chars.TryGetValue(ef.Target, out dc) && F(dc.E, "Health", 1) <= 0) { T.Add("(target killed by the hit)|" + kv.Key + " buff", true); continue; } }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target && owned.ContainsKey(Id(e)) && owned[Id(e)] == ef.Source);
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + "(" + CharType(chars, ef.Target) + ")" + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            // synced Duration is truncated to 0.01 s (Silence 0.309 -> 0.30, 0.558 -> 0.55)
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006 || (TruncatedDurations && Math.Abs(F(m, "Duration", -1) - Math.Floor(ef.Duration * 100 + 1e-4) / 100) < 0.002), "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.ApplyBuff && ef.Amount > 0 && SeenField(m, "SlowFactor")) Check(kv.Key, "slowFactor:" + bname, Math.Abs(F(m, "SlowFactor", -1) - ef.Amount) < 0.006, "t" + t.Number + " recorded " + F(m, "SlowFactor", -1) + " predicted " + ef.Amount);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition");
                if (tp.HasValue)
                {
                    Char tk; var p0 = chars.TryGetValue(ef.Target, out tk) ? CurrentPos(tk) : ef.Position - ef.Direction * ef.Amount;
                    var want = ef.Note == "ToPoint" ? ef.Position : p0 + ef.Direction * ef.Amount;
                    var spec = ef.Note == "ToPoint" ? null : KnockbackRules.For(cat.Find(kv.Key));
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
                    if (DiagKb)
                    {
                        string extra = "";
                        KitObject srcO; ObjById.TryGetValue(ef.Cause, out srcO); var src = srcO != null ? new Live { O = srcO } : null; Char oc; chars.TryGetValue(ef.Source, out oc);
                        if (src != null && kv.Key == "ChaosGrip")
                        {
                            var st = src.O.State.Vec("StartPosition"); var sd = V2.Norm(src.O.State.Vec("Direction")); var rel = tp.Value - st;
                            var op = oc != null ? CurrentPos(oc) : st; var rel2 = tp.Value - op;
                            extra = " | along " + V2.Dot(rel, sd).ToString("0.00") + " perp " + V2.Dot(rel, V2.Right(sd)).ToString("0.00") + " fromOwnerNow " + V2.Len(rel2).ToString("0.00") + " ownerAlong " + V2.Dot(rel2, sd).ToString("0.00") + " ownerPerp " + V2.Dot(rel2, V2.Right(sd)).ToString("0.00")
                                + " charge " + src.O.State.Float("ChargeupFraction", -1) + " age " + (t.Ms - src.O.SpawnMillis) + " aimLen " + (oc != null ? F(oc.E, "AimLength", -1) : -1) + " ownerMovedSinceCast " + V2.Dist(op, st - sd * 0.5f).ToString("0.00");
                        }
                        Out.WriteLine("KB " + kv.Key + " t" + t.Number + " recTP " + tp.Value + " want " + want + " p0 " + p0 + " recDur " + F(m, "Duration", -1) + " predDur " + ef.Duration + " |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00") + " input " + (tk != null ? (Vec(tk.E, "InputDirection") ?? default(Vector2)).ToString() + " ms " + F(tk.E, "MovementSpeed", 0) : "?") + extra);
                    }
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00") + " |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00") + " input " + (tk != null ? (Vec(tk.E, "InputDirection") ?? default(Vector2)).ToString() + " ms " + F(tk.E, "MovementSpeed", 0) : "?"));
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
        // evidence: recorded surge debuffs vs their area (distance from the area centre, area age)
        foreach (var e in spawnedBuffs)
        {
            if (e.TypeName != "GrimoireOfChaosSurgeDebuff") continue;
            var ar = Ref(e, "AreaSpell"); KitObject ao; Char tc;
            if (ar == null || !ObjById.TryGetValue(ar.Value, out ao) || !chars.TryGetValue(Ref(e, "Target") ?? default(EntityId), out tc)) continue;
            double dd = V2.Dist(tc.Pos, ao.State.Vec("Position")); bool first = t.Ms - ao.SpawnMillis <= ctx.Frame + 1;
            Measure("GrimoireOfChaosSurgeDebuff distance from area centre (pre-move, m) " + (first ? "first tick" : "later"), dd);
        }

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
            if (DiagDup)
            {
                var bolt = live.Values.FirstOrDefault(x => x.O != null && x.O.Id == ef.Cause); Char oc; chars.TryGetValue(ef.Source, out oc);
                var tome = ctx.Objects(ef.Source, default(EntityId), cat.Find("TomeOfDestruction").Id).FirstOrDefault();
                Out.WriteLine("DUP t" + t.Number + " recStart " + Vec(m, "StartPosition") + " recDir " + Vec(m, "Direction") + " recRange " + F(m, "Range") + " | bolt start " + (bolt != null ? bolt.O.State.Vec("StartPosition").ToString() : "?") + " dir " + (bolt != null ? bolt.O.State.Vec("Direction").ToString() : "?") + " range " + (bolt != null ? bolt.O.State.Float("Range", 0).ToString() : "?")
                    + " | owner " + (oc != null ? CurrentPos(oc).ToString() : "?") + " aim " + ctx.AimOf(ef.Source) + " tome " + (tome != null ? tome.State.Vec("Position").ToString() : "?") + " aimOff " + (tome != null ? tome.State.Vec("AimPositionOffset").ToString() : "?"));
            }
            var rd = Vec(m, "Direction");
            if (rd.HasValue && V2.Len(ef.Direction) > 0.5f)
            {
                double ang = Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(V2.Norm(rd.Value), V2.Norm(ef.Direction))))) * 180 / Math.PI;
                Measure(kv.Key + " -> " + sname + " spawn direction error (deg)", ang);
                Check(kv.Key, "spawnDirection<=3deg:" + sname, ang <= 3, "t" + t.Number + " recorded " + rd.Value + " predicted " + ef.Direction);
            }
        }
        foreach (var e in spawnedOwned)
        {
            if (!SpawnRecall.Contains(e.TypeName)) continue;
            if (!visible(owned[Id(e)])) continue;
            Check("recall:spawn " + e.TypeName, "explained", usedS.Contains(e), "t" + t.Number + " recorded " + e.TypeName + " spawn at " + Vec(e, "Position") + " not predicted");
        }
    }


    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefixes (';')
        new[]{"ArcaneFire","Projectile","script","flight = Projectile; enemy hit Damage 8 (+FaceMelt 2 on a Shackled target) + EnergyGain 4 (characters only); Exhaust: chain counter per (Ezmo, target) - the 1st hit creates ExhaustDebuff, the 3rd (ExhaustTriggerValue) applies GradualSlow 0.5 s (characters only); spawns the Tome copy","ArcaneFire;recall:ExhaustDebuff;recall:GradualSlow"},
        new[]{"ArcaneFireDuplicate","Projectile","script","Tome copy: spawned on the ArcaneFire's tick while TomeOfDestruction is live, at tome Position + SpawnOffset (-0.2 along) aimed at the cursor point (owner + AimDirection x AimLength); Damage 4, no energy; own Exhaust chain (ExhaustMimicDebuff)","ArcaneFireDuplicate;recall:spawn ArcaneFireDuplicate;recall:ExhaustMimicDebuff"},
        new[]{"ChaosGrip","Projectile","script","charged flight; hit Damage lerp(MinDamage 12, MaxDamage 22, ChargeupFraction) (+Collapse lerp 4-8, +FaceMelt) + EnergyGain 8; Knockback 0.5 s to StartPosition + unit(target - StartPosition) x TargetRange 4; Disruption Silence lerp(0.3, 0.6, charge) (synced Duration truncated to 0.01)","ChaosGrip;recall:Knockback;recall:Silence"},
        new[]{"Shackle","Strikes","script","Throw (TimeUntilHit 0.3) landing on its removal tick (post-move poses): every enemy within Radius 1 (+SpellCollisionRadius) of TargetPosition: Damage 10 + EnergyGain 7 (characters) + ShackleDebuff 2 s; Undermine Weaken 0.4 / 3 s","Shackle;recall:ShackleDebuff;recall:Weaken"},
        new[]{"Displace","Movement","script","TravelBuff motion (Movement) + RecastBuff (data); the travel end gives WreakHavocBuff 2.5 s and Whizz GradualHaste 0.5 / 2 s (Displace and DisplaceRecast)","Displace;DisplaceRecast;recall:WreakHavocBuff;recall:GradualHaste"},
        new[]{"TomeOfDestruction","Effects","script","tome buff with a synced Position (3.5 s); spawn: enemies within KnocbackRadius 2 pushed along unit(target - tome) by KnockbackRange 2 - distance, Duration 0.3 x remaining / 2, shared input influence; TomeOfRestoration HoT to each ally the first tick it is within Radius 4","TomeOfDestruction;recall:TomeOfRestorationBuff"},
        new[]{"GrimoireOfChaosArea","Strikes","script","GrimoireOfChaosThrow (0.2 s) creates it; from the first tick after its spawn, each enemy within 5 m (measured, no constant) gets SurgeDebuff (pull link) once; removal (2 s): enemies within ExplosionRadius 3 take Damage 50 (+GrimoireOfDeath 10) and a knockback 3.5 / 0.25 s away from the centre (shared input influence)","GrimoireOfChaosArea;recall:GrimoireOfChaosSurgeDebuff"},
        new[]{"SiphonLifeChannel","Effects","script","EX channel Ticks 8 over 1.75 s (KitTicks): nearest enemy within Range 5 inside the Angle 15 cone of Direction takes Damage 4; Ezmo heals Healing 4","SiphonLifeChannel"},
    };
    static readonly string[][] RiteTable = {
        new[]{"ExhaustUpgrade","script","ArcaneFireScript: ExhaustDebuff / ExhaustMimicDebuff stacks, GradualSlow (ExhaustTiggeredDebuff) ExhaustDuration 0.5 at ExhaustTriggerValue 3"},
        new[]{"FaceMeltUpgrade","script","ArcaneFire / ChaosGrip +FaceMeltDamage 2 on a target holding FaceMeltDebuff (ShackleDebuff)"},
        new[]{"UndermineUpgrade","script","ShackleScript: UndermineDebuff (Weaken 0.4) UndermineDuration 3"},
        new[]{"CollapseUpgrade","script","ChaosGripScript +lerp(MinDamageBonus 4, MaxDamageBonus 8, ChargeupFraction)"},
        new[]{"DisruptionUpgrade","script","ChaosGripScript: DisruptionDebuff (Silence) lerp(MinDuration 0.3, MaxDuration 0.6, ChargeupFraction)"},
        new[]{"KeepAwayUpgrade","script","ChaosGripScript: pushes the target along the flight by TargetRange x (1 + BonusFactor 0.2) instead of pulling (v410 corrected: 10/10 TargetPositions)"},
        new[]{"WreakHavocUpgrade","script","DisplaceScript: WreakHavocBuff WreakHavocDuration 2.5 (ammo/ability swap ArcaneFireHavocAbility: cast pipeline)"},
        new[]{"WhizzUpgrade","script","DisplaceScript: WhizzBuff (GradualHaste) WhizzFactor 0.5 for WhizzDuration 2"},
        new[]{"TomeOfRestorationUpgrade","script","TomeOfDestructionScript: TomeOfRestorationBuff (HoT 16 / 8 ticks / 3.5 s, leash) to allies within Radius 4"},
        new[]{"GrimoireOfDeathUpgrade","script","GrimoireOfChaosAreaScript +BonusDamage 10 (BonusPullForceFactor 0.25: pull, not scored)"},
        new[]{"ChaosBarrageUpgrade","generic","Displace refills Arcane Fire ammo (BonusAmmo / MaxAmmo; cast pipeline)"},
        new[]{"BoltedUpgrade","generic","BoltedBuff weapon charges (cast pipeline; BoltedBuff not networked)"},
        new[]{"WarlocksGripUpgrade","generic","ability swap ChaosGripWarlockAbility (Rites engine), RangeBonus"},
        new[]{"SpellEaterUpgrade","exception","ArcaneBarrier counter: heal / damage per charge (not scripted)"},
        new[]{"ImpRushNewUpgrade","exception","ArcaneBarrier counter: haste + cooldown decrease (not scripted)"},
        new[]{"ArcaneBarrageUpgrade","exception","ArcaneBarrier recast ArcaneBarrage projectile (not seen in v409)"},
    };
    static readonly string[][] OtherObjects = {
        new[]{"Stormcaller","champion","Ezmo (ledger 1377055301)"},
        new[]{"ArcaneFireAbility, ArcaneFireHavocAbility, ChaosGripAbility, DisplaceAbility, DisplaceRecastAbility, ArcaneBarrierAbility, ShackleAbility, TomeOfDestructionAbility, GrimoireOfChaosAbility, SiphonLifeAbility, ArcaneWardAbility","Cast","ability rows: release timing / energy / cooldown by the Cast library; not kit scripts"},
        new[]{"ArcaneFireRecharge","Cast","RechargeBuff: Arcane Fire ammo (one per release; replaced while recharging)"},
        new[]{"DisplaceRecastBuff","Effects","RecastBuff from Displace data (RecastAbilityDuration 1.8)"},
        new[]{"GrimoireOfChaosThrow","Strikes","Throw component (landing creates GrimoireOfChaosArea)"},
        new[]{"ArcaneBarrierBuff","Effects","exception: DirectionalShield + DirectHitCounter (Angle 180, 1.5 s), Blessings per damage blocked: not scripted"},
        new[]{"ArcaneWardSingleTarget, ArcaneWard","Effects","EX ally shield (ShieldAmount 28, restores 6 Arcane Fire charges): no v409 release"},
        new[]{"GrimoireOfChaosSurgeDebuff pull","Movement","exception: BuffLinkEffect pull toward the area (Force 2, ControlFactor 4): motion not scored"},
    };
    static readonly List<string> Findings = new List<string> {
        "Ezmo's retail folder is Characters\\Stormcaller (champion type Stormcaller 1377055301 = ledger id). No v410 recording has a Stormcaller; 3 v409 recordings do (240124-082340: a 3v3 all-Ezmo match with dummies, 18 champion entities over the rounds; 240402-050538; 250728-064341). They decode with dataserver/data/v409; the v410 RetailCatalog supplies the constants.",
        "Releases (AbilityCastCount steps x CastingAbilityType): ArcaneFireHavocAbility 1186, ArcaneFireAbility 1029, DisplaceAbility 215, DisplaceRecastAbility 191, ChaosGripAbility 128, ShackleAbility 96, ArcaneBarrierAbility 78, TomeOfDestructionAbility 57, GrimoireOfChaosAbility 24, SiphonLifeAbility 10 (+Galopp/? 73). Recorded cast objects: ArcaneFire 1918 (about 300 Arcane Fire releases have no projectile on the wire because it was out of the recorder's sight; they are the '(none predicted)' energy rises), ArcaneFireDuplicate 286, ChaosGrip 118, Displace 215 / DisplaceRecast 191, Shackle 96, ArcaneBarrierBuff 78, TomeOfDestruction 57, GrimoireOfChaosThrow 24, SiphonLifeChannel 10. No ArcaneWard (EX barrier) release in v409.",
        "Rites equipped by the Ezmos: WreakHavoc, Whizz, Disruption, ImpRushNew 19 each, Exhaust 13, Collapse / Undermine / GrimoireOfDeath / ChaosBarrage / SpellEater 6, TomeOfRestoration / FaceMelt 3; KeepAway, WarlocksGrip, Bolted and ArcaneBarrage never (their rules are untested).",
        "Arcane Fire: Damage 8 + EnergyGain 4 on characters (hits on RiteOfMap objects give no energy: all-targets 916/998). The Tome copy (ArcaneFireDuplicate, Damage 4) gives no energy although it inherits EnergyGain 4 (0/100 with it).",
        "Exhaust (measured): two independent chains per (Ezmo, target): ArcaneFire hits (ExhaustDebuff) and copy hits (ExhaustMimicDebuff). The chain's first hit spawns its buff (no stack count on the wire), the following hits count while that buff lives, and the 3rd hit (ExhaustTriggerValue) spawns ExhaustTiggeredDebuff = GradualSlow 0.5 s and ends the chain buff on that tick. Chains also run on RiteOfMap objects but those get no slow (133/146 with slows on objects). The first model (one buff per hit) scored ExhaustDebuff 301/611, GradualSlow recall 15/143; chains: 329/331, recall 142/143. The chain buff's own expiry (0.07-1.1 s, no payload) follows another rule (likely the owner's ArcaneFireRecharge); the gate takes it from the recording.",
        "Tome of Destruction copy: one ArcaneFireDuplicate per ArcaneFire on the same tick while the tome lives, from tome Position + SpawnOffset.y (-0.2) along its direction, aimed at the owner's cursor point (Ezmo pose + AimDirection x AimLength, synced Aiming state): position within 0.15 m 280/283 (0.01 m median), direction within 3 deg 173/283 (2.4 deg median, p90 8 deg). Aiming at the bolt's own aim point gave 243/283 and 74/283; parallel to the bolt 173/283 and 23/283.",
        "Chaos Grip: damage lerp(12, 22, ChargeupFraction) (Collapse +lerp(4, 8)); the pull lands exactly TargetRange 4 from the projectile StartPosition toward the target (|TP - Start| = 4.00 on every hit): TargetPosition within 0.35 m 42/54 (0.12 m median) vs Start + Direction x 4 27/54 and owner-pose / cursor variants 2-25/54. Disruption: Silence lerp(MinDuration 0.3, MaxDuration 0.6, charge); the synced Duration is truncated to 0.01 s (0.309 -> 0.30), 43/43 with truncation vs 33/43 without.",
        "Shackle hits every enemy within Radius 1 (+SpellCollisionRadius) of TargetPosition (two-target Shackles: damage 44/46 vs 37/46 single-target); Damage 10, EnergyGain 7 per character hit, ShackleDebuff 2 s, Undermine Weaken 0.4 / 3 s.",
        "Displace / DisplaceRecast end (TravelBuff removal): WreakHavocBuff 2.5 s and Whizz GradualHaste (0.5) 2 s on Ezmo: 653/656 (two recasts are one tick late).",
        "Tome of Destruction spawn push: TargetPosition = target + unit(target - tome) x (KnockbackRange 2 - distance) plus the shared input influence (KnockbackRules), Duration = 0.3 x remaining / 2: 25/25 within 0.35 m (0.05 m median; exact-point model 13/25); durations exact 21/25 (others 0.01-0.02 s off). TomeOfRestorationBuff goes to each ally the first tick it is within Radius 4 of the tome (5/6; at the spawn only: 0/3).",
        "Grimoire of Chaos: the SurgeDebuff (BuffLinkEffect pull) goes to enemies within about 5 m of the area from the tick after its spawn (radius scan 3/4.5/5/5.5/6 m recalled 31/42/46/44/44 of 50; no constant names 5, possibly ExplosionRadius 3 + Force 2); explosion at removal: Damage 50 (+GrimoireOfDeath 10) within ExplosionRadius 3, knockback 3.5 / 0.25 s from the centre (10/10 within 0.35 m). Four predicted dummy knockbacks at one explosion (t1911) and one at t3483 are absent in the recording.",
        "Siphon Life (10 casts): Ticks 8 / 1.75 s, Damage 4 to the nearest enemy in the 15 deg / 5 m cone, Ezmo heals 4 per damaging tick (heal 9/9, damage 8/9).",
        "Open: Arcane Barrier (78 casts; DirectionalShield counter, Blessings, SpellEater heal / ImpRush haste) is not scripted; ArcaneWard has no evidence; Exhaust chain-buff expiry rule; Chaos Grip pull misses 12/54 at 0.35-1.2 m; Tome knockback duration rounding (4/25); Grimoire surge radius has no constant; SurgeDebuff pull motion and GrimoireOfDeath BonusPullForceFactor are not scored; Projectile component flights (ArcaneFire hit 1044/1071, range end 670/692) are the Projectile library's residue.",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "KitApi (additive): an AimPointOf(champion) / AimLengthOf query (synced Aiming state AimDirection + AimLength) so scripts can aim at the cursor point (Tome copy). The Ezmo gate exposes it today by wrapping the champion as a KitObject in IKitWorld.TryObject (State AimDirection, AimLength, Position); HOST-CONTRACT.md should either bless that or add the query.",
        "Movement/KnockbackRules: Chaos Grip (KnockbackType 39, Duration 0.5, no KnockbackRange, TargetRange 4) is a 'pull to point' rule: TargetPosition = source StartPosition + unit(target - StartPosition) x TargetRange, no input influence (KnockbackMoveFactor 0). Tome of Destruction is 'push to radius': distance = KnockbackRange - |target - Position|, Duration = KnockbackDuration x distance / KnockbackRange (+input influence). Both are scripted here (Knockback with Direction/Amount; Note ToPoint = exact TargetPosition in Position).",
        "HOST-CONTRACT: KitEffect Knockback Note 'ToPoint' (Position is the absolute TargetPosition, no input influence) is used by EzmoKit; hosts should honour it or KitApi should get an explicit field.",
        "Effects/Buffs: synced buff Duration is truncated to 0.01 s (Disruption Silence 0.309 -> 0.30); hosts writing scaled durations should truncate the same way.",
        "Effects: a shared 'chain counter' buff rule (hit count kept while a marker buff lives; the Nth hit applies a trigger buff and ends the marker): Exhaust here. Its expiry looks tied to the owner's ArcaneFireRecharge (open).",
        "Strikes/AreaObject: GrimoireOfChaosArea surge (BuffType applied once per enemy entering a ~5 m radius, BuffLinkEffect pull Force 2 / ControlFactor 4) needs an Area 'link buff on entry' rule and a pull component; the radius is not a constant (measured 5 m).",
        "Gate tooling: a shared v409 replay-world helper (same request as Blossom); EzmoGate copies BlossomGate's loader and Pestilus's heal check.",
    };

    /// <summary>Measured switches: chosen value and the alternatives tried (gate runs with --variant, 2026-11-29).</summary>
    static readonly Dictionary<string, object> Alternatives = new Dictionary<string, object> {
        { "DuplicateEnergy", "false (chosen): ArcaneFireDuplicate energy not predicted, Arcane Fire energy 928/928; true: ArcaneFireDuplicate|energy 0/100, (mixed) energy 0/12" },
        { "EnergyOnCharactersOnly", "true (chosen): ArcaneFire energy 928/928, Shackle 50/51; false: ArcaneFire 916/998, ChaosGrip 56/64, Shackle 45/52" },
        { "ExhaustChains", "true (chosen): ExhaustDebuff 329/331, GradualSlow 133/135, recall GradualSlow 142/143; false (count live buffs + 1): ExhaustDebuff 301/611, GradualSlow 8/27 + 7/20, recall 15/143" },
        { "ExhaustSlowCharactersOnly", "true (chosen): ArcaneFire GradualSlow 133/135; false: 133/146 (RiteOfMap objects never slowed)" },
        { "ShackleHitsAll", "true (chosen): Shackle damage 44/46, energy 50/51, ShackleDebuff 54/55; false (nearest only): damage 37/46, energy 43/49, recall ShackleDebuff 47/55" },
        { "GripDestination", "8 (chosen, Start + unit(target - Start) x TargetRange): 42/54 within 0.35 m, 0.12 m median; 9 (post-move target): 42/54; 0 (Start + Direction x 4): 27/54; 10 (projectile pos): 27/54; 7: 25/54; 4: 24/54; 2: 9/54; 3: 7/54; 6: 7/54; 5: 2/54; 1: 0.69 m median" },
        { "DuplicateAim", "3 (chosen, cursor point = owner + AimDirection x AimLength): direction 173/283, position 280/283; 0 (bolt aim point): 74/283, 243/283; 2: 74/283, 250/283; 1 (parallel): 23/283, 173/283" },
        { "TomeInputInfluence", "true (chosen): Tome knockback within 0.35 m 25/25 (0.05 m median); false (exact point): 13/25 (0.35 m median)" },
        { "RestorationContinuous", "true (chosen): TomeOfRestorationBuff 5/6, recall 5/6; false (spawn only): 0/3, recall 0/6" },
        { "SurgeRadius", "5 (chosen): surge recall 46/50, predicted 46/50; 3 (ExplosionRadius): 31/50 (29/29 without continuous); 4.5: 42/50; 5.5: 44/50 (44/53 predicted); 6: 44/50 (44/53)" },
        { "SurgeOnFirstTick", "true (chosen); false (spawn tick): surge 2/43" },
        { "ExplosionOnSurgedOnly", "false (chosen): Grimoire damage 8/8; true: 5/8" },
        { "TruncatedDurations (gate)", "on: Silence duration 43/43; off: 33/43" },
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
        var scripts = EzmoKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(EzmoKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Ezmo kit scripts (dataserver/Kits/Ezmo; retail folder Characters\\Stormcaller) replay-seeded against every v409 recording with a Stormcaller (no v410 recording has one; v409 gameplay = v410, only SharedSeason* types differ). Replays decoded with dataserver/data/v409 (NetworkStructure.bin + Gameplay.go.bin); constants from the v410 retail catalog. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; hits use the recorded removal Target; throws and areas land on their recorded removal tick." },
            { "summary", new Dictionary<string, object> { { "byVersion", GateEvidence.Summary() }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "releases", Releases }, { "castObjectSpawns", CastObjectSpawns },
            { "replays", replays }, { "measuredSwitches", measured }, { "measuredAlternatives", Alternatives }, { "kitTable", table },
            { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] } }).ToList() },
            { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "note", r[2] } }).ToList() },
            { "checks", T.Json() }, { "distributions", dist }, { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes (they count in allAttributed, not in the kit table). recall:* rows count recorded Ezmo-owned spawns explained by a prediction on the same tick." } };
        Out.WriteLine(GateEvidence.Line());
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        Out.WriteLine("releases: " + string.Join(", ", Releases.Select(kv => kv.Key + " " + kv.Value)));
        Out.WriteLine("cast objects: " + string.Join(", ", CastObjectSpawns.Select(kv => kv.Key + " " + kv.Value)));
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
