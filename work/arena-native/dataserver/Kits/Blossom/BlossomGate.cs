// BlossomGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...] [--data <v409 dir>]
// Replay-seeded gate for the Blossom kit scripts (Kits/Blossom/BlossomKit.cs; retail folder Characters\Druid). Blossom has no v410 recording:
// the evidence is the v409 recordings (installed ClientReplays + Old\409\ClientReplays) decoded with the v409 schema in dataserver/data/v409
// (NetworkStructure.bin + Gameplay.go.bin). v409 -> v410 changes only SharedSeason* types (Data host - v409 round trip.json), so the v410 retail
// catalog supplies the constants. Same host model as PolomaGate: the gate mirrors the recorded world tick by tick, creates a KitObject for every
// Blossom-owned object a script drives (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like
// MatchSim would, and compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : predicted Damage by Blossom vs her Damage stat rise
//   energy   : predicted EnergyGain vs her Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted effective heals (min(amount, MaxRecoveryHealth - Health)) vs her Support stat rise
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, knockback TargetPosition) vs recorded Blossom-owned buff spawns
//   spawns   : predicted Spawn (BoomBloom, LesserBoomBloom) vs recorded owned spawns (type, position)
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
// Host events: projectile hits = recorded removal Target; piercing hits (ForceOfNatureProjectile) = the Projectile component's PierceHits
// plus the removal's Target / LastTargetHit; releases = AbilityCastCount steps attributed to CastingAbilityType.
// Report: outputs/Data host - Blossom kit gate.json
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
using DataHost.Kits.Blossom;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class BlossomGate
{
    static TextWriter Out;
    static readonly string[] V409 = { "240402-044801", "240403-052448", "240403-053732", "240725-044814", "240725-050045", "250714-051224", "250728-055002",
        "250728-060024", "250728-063437", "250728-064341", "250729-183454", "251029-043923", "251029-045047", "260428-175134", "260520-153700" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;
    const int ReplacedPayload = 236468642, RangeEnd = -1913042087, WallPayload = -659385717;
    const string Champion = "Druid";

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
        foreach (var dir in new[] { RetailPaths.Replays, Path.Combine(root, @"Old\409\ClientReplays") })
        {
            if (!Directory.Exists(dir)) continue;
            var f = Directory.GetFiles(dir, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn));
            if (f != null) return f;
        }
        return null;
    }

    static int Run(string[] args, string root)
    {
        var replays = V409;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string dataDir = null; for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--data") dataDir = args[i + 1];
        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        if (dataDir == null) dataDir = Path.GetFullPath(Path.Combine(exeDir, @"..\data\v409"));
        if (!File.Exists(Path.Combine(dataDir, "NetworkStructure.bin"))) dataDir = Path.Combine(root, @"Old\409");
        string repo = Path.GetFullPath(Path.Combine(exeDir, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant" || args[i - 1] == "--data"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Blossom kit gate.json");

        var schema = NetworkSchema.LoadClient(dataDir, new NetworkSchemaOptions { GameplayVersion = 409 });
        Out.WriteLine("v409 schema " + schema.NumTypes + " types from " + dataDir);
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        BlossomKit.Install(cat);
        BlossomKit.ApplyOwnModifiers = true;   // the gate runs scripts without the host, so the kit applies its own damage/heal multipliers
        var D = BlossomKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(BlossomData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var abilityCast = new Dictionary<int, int>();   // ability -> cast object
        foreach (var t in cat.Types.Where(t => kitTypes.Contains(t.Id) && t.Is("Ability"))) { int co = t.TypeId("CastObject"); if (co != 0) abilityCast[t.Id] = co; }
        var replayInfo = new List<object>();

        foreach (var rn in replays)
        {
            var file = FindReplay(root, rn);
            if (file == null) { Out.WriteLine("missing " + rn); continue; }
            var hdr = ReplayReader.ReadHeader(file); Rec = rn;
            if (hdr.GameplayVersion != 409) { Out.WriteLine(rn + ": GameplayVersion " + hdr.GameplayVersion + ", skipped"); continue; }
            MapGeometry map = null;
            try { map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12"); map.SetCollision(MapGeometry.SpawnBlock, false); }
            catch (Exception ex) { Out.WriteLine(rn + ": map " + hdr.Map + " not loaded (" + ex.GetType().Name + "); walls off"); map = null; }
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, schema).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, schema);
            var chars = new Dictionary<EntityId, Char>(); var blossom = new HashSet<EntityId>();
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
                        if (e.TypeName == Champion) blossom.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (blossom.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null) continue;   // every champion (enemy rites: Dehydration)
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                // releases: AbilityCastCount steps on Blossom (spec R2), attributed to CastingAbilityType
                foreach (var b in blossom)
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
                    if (blossom.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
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
                    if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, Reason(kv.Value.Record)); }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, blossom, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
            Out.WriteLine(rn + ": Druid " + string.Join(",", blossom) + " ticks " + ticks + " releases " + releases + " scripted objects " + objects + (map == null ? " (no map)" : ""));
            if (blossom.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "folder", Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))) + "\\" + Path.GetFileName(Path.GetDirectoryName(file)) }, { "gameplayVersion", hdr.GameplayVersion }, { "matchType", hdr.MatchType }, { "druid", blossom.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "releases", releases }, { "scriptedObjects", objects },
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
        var f = typeof(BlossomKit.Measured).GetField(p[0]); if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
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
        "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell", "VoiceOverEffectEvent" };
    static readonly HashSet<string> SpawnRecall = new HashSet<string>(StringComparer.Ordinal) { "BoomBloom", "LesserBoomBloom" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> blossom, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, BlossomData D, Dictionary<EntityState, Live> live)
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

        foreach (var a in blossom)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sup = F(c.E, "Support", 0);
            var mineNow = effList.Where(x => x.kv.Value.Source == a || (x.kv.Value.Kind == KitEffectKind.Energy && x.kv.Value.Target == a)).Select(x =>
            {
                var ef = x.kv.Value;
                if (ef.Kind == KitEffectKind.Heal)
                {
                    float full = ef.Amount; ef.Amount = (float)healEff[x.i];
                    // Support credit (measured): effective heal + the Empower bonus share of it, credited once more to the Empower's provider
                    float bonus = ef.Payload != null ? ef.Payload.Float("EmpowerBonus", 0) : 0;
                    ef.Duration = BlossomKit.Measured.SupportCreditsEmpowerBonus && ef.Amount > 0 ? ef.Amount + bonus : ef.Amount;   // measured: the credit is not capped by room
                }
                if (ef.Kind == KitEffectKind.Energy && ef.Note == "ScaleByHealed" && ef.Duration > 0)
                {
                    var srcObj = ef.Cause;
                    var heal = effList.FirstOrDefault(h => h.kv.Value.Kind == KitEffectKind.Heal && h.kv.Value.Cause == srcObj);
                    double healed = heal != null ? healEff[heal.i] : ef.Duration;
                    double raw = ef.Amount * healed / ef.Duration; int mode = (int)BlossomKit.Measured.NourishEnergyRounding;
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
                        var sp2 = new KnockbackSpec { Type = spec.Type, Def = spec.Def, From = spec.From, MoveFactor = spec.MoveFactor, Range = ef.Amount, Duration = ef.Duration, Influence = spec.Influence, CanCastAbilities = spec.CanCastAbilities };
                        var hit = new KnockbackHit { TargetPos = p0, OwnerPos = p0 - ef.Direction, SourceCenter = p0 - ef.Direction, SourceDirection = ef.Direction, OwnerAim = ef.Direction,
                            InputDirection = Vec(tk.E, "InputDirection") ?? default(Vector2), MovementSpeed = (float)F(tk.E, "MovementSpeed", 0) };
                        Vector2 kdir; float kdur; KnockbackRules.Plan(sp2, hit, out want, out kdur, out kdir);
                    }
                    Measure(kv.Key + " knockback TargetPosition error without input influence (m)", V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount));
                    double err = V2.Dist(tp.Value, want); Measure(kv.Key + " knockback TargetPosition error (m)", err);
                    Measure(kv.Key + " knockback |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    if (kv.Key == "ForceOfNatureProjectile" && DiagFon)
                    {
                        var lp = live.Values.FirstOrDefault(x => x.O != null && x.O.Id == ef.Cause); Char oc; chars.TryGetValue(ef.Source, out oc);
                        var dv = tp.Value - p0; float along = dv.X * ef.Direction.X + dv.Y * ef.Direction.Y;
                        Out.WriteLine("FON t" + t.Number + " age " + (lp != null ? (t.Ms - lp.O.SpawnMillis).ToString() : "?") + " travel " + (lp != null && lp.P != null ? V2.Dist(lp.P.Position, lp.P.StartPosition).ToString("0.00") : "?")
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
        var emp = BlossomKit.Data.NaturesPresenceBuff;
        Func<Char, string> star = x => { List<KitBuffView> l; return DiagBuffs != null && DiagBuffs.TryGetValue(x.Id, out l) && l.Any(b => b.TypeId == emp) ? "*" : ""; };
        return string.Join(" ", chars.Values.Where(x => x.Team == team && !double.IsNaN(x.Health)).Select(x => new { x, d = F(x.E, "Health", x.Health) - x.Health, dd = x.DmgPrev >= 0 ? F(x.E, "Damage", x.DmgPrev) - x.DmgPrev : 0 }).Where(z => Math.Abs(z.d) > 0.01 || z.dd > 0.01)
            .Select(z => z.x.Id + "(" + z.x.E.TypeName + star(z.x) + BuffNames(z.x.Id) + ")" + (z.d > 0 ? "+" : "") + z.d.ToString("0.##") + "/room" + (z.x.MaxRecovery - z.x.Health).ToString("0.#") + (z.dd > 0.01 ? " dmg+" + z.dd.ToString("0.##") : "")));
    }
    static bool DiagFon = Environment.GetEnvironmentVariable("BLOSSOM_DIAG_FON") == "1";
    static Dictionary<EntityId, List<KitBuffView>> DiagBuffs; static RetailCatalog DiagCat;
    static string BuffNames(EntityId id) { List<KitBuffView> l; if (DiagBuffs == null || !DiagBuffs.TryGetValue(id, out l) || l.Count == 0) return ""; return "{" + string.Join(",", l.Select(b => Name(DiagCat, b.TypeId))) + "}"; }
    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefixes (';')
        new[]{"Thwack","Projectile","script","flight = Projectile; enemy hit Damage 10 + EnergyGain 7 (characters), knockback 0.5/0.25 along Direction","Thwack"},
        new[]{"ThwackHeavy","Projectile","script","charged Thwack (NatureEnergy): Damage 20 + EnergyGain 7, knockback, Slow 0.4 / 1.5 s; WeakeningPitch Weaken 0.3","ThwackHeavy"},
        new[]{"BoomBloomProjectile","Projectile","script","flight = Projectile; hit Damage 15 + EnergyGain 10 + knockback 1/0.2; flight end spawns BoomBloom at the projectile","BoomBloomProjectile"},
        new[]{"BoomBloom","Effects","script","inert 1.1 s; removal: Stun 0.8 s (+Pollen 0.5) on enemies within Radius 2.65","BoomBloom;recall:spawn BoomBloom"},
        new[]{"LesserBoomBloom","Effects","script","FarewellGift rite: spawned at the Hop start; removal: Stun 0.8 s within Radius 2","LesserBoomBloom;recall:spawn LesserBoomBloom"},
        new[]{"Nourish","Projectile","script","AOEProjectile; landing: allies in Radius 1.6: HealAmount 12 (+Kindhearted 2) + NourishBuff; EnergyGain 5","Nourish"},
        new[]{"NourishBuff","Effects","script","HoT: Healing 8 (+Kindhearted 4) over 4 ticks / 6 s","NourishBuff;recall:NourishBuff"},
        new[]{"MrStumpy","Strikes","script","Throw creates it; InitialHealing 12, then Healing 30 over 5 ticks to allies within Radius 3.3","MrStumpy"},
        new[]{"HealthfulBarkMrStumpy","Strikes","script","HealthfulBark variant (MaxHealth 45); same script + BonusHealing","HealthfulBarkMrStumpy"},
        new[]{"ForceOfNatureProjectile","Projectile","script","piercing flight; per enemy Damage 20 (+Crescendo 8), Weaken 0.5 / 2 s, knockback","ForceOfNatureProjectile;recall:Weaken"},
        new[]{"Instinct","Movement","script","Dash; end: InstinctStealth (Cautious: InstinctStealthCautious); NaturesPresence HealthfulBarkBuff; FarewellGift LesserBoomBloom","Instinct;recall:InstinctStealth;recall:InstinctStealthCautious;recall:HealthfulBarkBuff"},
        new[]{"InstinctRecast","Movement","script","HopAndSkip recast dash (YieldStealth False)","InstinctRecast"},
    };
    static readonly string[][] RiteTable = {
        new[]{"WeakeningPitchUpgrade","script","ThwackScript: heavy hit Weaken WeakeningPitchWeakenFactor"},
        new[]{"KindheartedUpgrade","script","NourishScript +KindheartedBonusHealing; NourishBuffScript +KindheartedBonusHealOverTime"},
        new[]{"PollenUpgrade","script","BoomBloomScript: Stun +Duration"},
        new[]{"CrescendoUpgrade","script","ForceOfNatureProjectileScript +CrescendoBonusDamage"},
        new[]{"FarewellGiftUpgrade","script","InstinctScript: LesserBoomBloom at the dash start"},
        new[]{"NaturesPresenceNewUpgrade","script","InstinctScript: HealthfulBarkBuff (Empower 0.3) BuffDuration 3 to allies within Radius 2"},
        new[]{"CautiousUpgrade","script","InstinctScript: InstinctStealthCautious instead of InstinctStealth"},
        new[]{"HealthfulBarkUpgrade","script","MrStumpyScript +BonusHealing per tick; HealthfulBarkMrStumpy / HealthfulBarkForestSanctuary types (cast object swap: Rites engine)"},
        new[]{"RefreshingSeedUpgrade","exception","MrStumpy haste (BuffType Haste, Duration 2, HasteFactor 0.35): trigger rule open"},
        new[]{"HopAndSkipUpgrade","generic","recast slot InstinctRecastAbility (cast pipeline / Rites engine)"},
        new[]{"NaturesCycleUpgrade","generic","NatureEnergy charge Factor (Rites engine / cast pipeline; Rage not scored here)"},
        new[]{"GrowingPowerUpgrade","generic","BoomBloom weapon charge factor (Rage; not scored)"},
        new[]{"FlutteringGraceUpgrade","generic","NourishBuff haste factor (Effects fold)"},
        new[]{"SharingUpgrade","exception","Tree of Life / Forest Sanctuary sharing (not scripted)"},
        new[]{"BloomBurstUpgrade","exception","BoomBloom on Stumpy/Sanctuary hits (not scripted)"},
        new[]{"PuffUpgrade","exception","Gust recast Puff projectile + self knockback (not scripted)"},
    };
    static readonly string[][] OtherObjects = {
        new[]{"Druid","champion","Blossom (ledger 543520739)"},
        new[]{"ThwackAbility, ChargedThwackAbility, NourishAbility, InstinctAbility, InstinctRecastAbility, MrStumpyAbility, BoomBloomAbility, GustAbility, PuffAbility, ForceOfNatureAbility, SurpriseAbility, ForestSanctuaryAbility","Cast","ability rows: release timing / energy / cooldown by the Cast library; not kit scripts"},
        new[]{"MrStumpyThrow, ForestSanctuaryThrow","Strikes","Throw component (landing creates MrStumpy / ForestSanctuary)"},
        new[]{"ForceOfNatureChannel, ForceOfNatureLeap","Effects/Movement","channel + hop; projectile spawns per tick (TickCurve) not scripted"},
        new[]{"GustBuff","Effects","exception: DirectionalShield reflect + push (KnockbackDistance 6, 0.35-0.8 s): not scripted"},
        new[]{"ForestSanctuary, ForestSanctuaryBuff, HealthfulBarkForestSanctuary","Effects","exception: sanctuary buff (8 casts)"},
        new[]{"Surprise","Movement","EX Hop (Tag) melee dash: 2 casts, not scripted"},
        new[]{"ButterflySwarm, NatureEnergy","(none)","champion components (passive heal, charge): not kit objects"},
    };
    static readonly List<string> Findings = new List<string> {
        "Blossom's retail folder is Characters\\Druid (champion type Druid 543520739 = ledger id). No v410 recording has a Druid; 15 v409 recordings do (13 installed + 2 in Old\\409\\ClientReplays; 251029-045047 is a 386-tick stub with no releases). They decode with dataserver/data/v409 (NetworkSchema.LoadClient(dir, GameplayVersion 409)); the v410 RetailCatalog supplies the constants (v409 -> v410 changes only SharedSeason* types).",
        "Releases (AbilityCastCount steps x CastingAbilityType): ThwackAbility 1714, NourishAbility 1035, ChargedThwackAbility 588, BoomBloomAbility 405, InstinctAbility 404, MrStumpyAbility 354, ForceOfNatureAbility 62, InstinctRecastAbility 34, GustAbility 26, ForestSanctuaryAbility 8, SurpriseAbility 2 (+ Galopp/Mount/? 42). Scripted cast objects: Thwack 1458, ThwackHeavy 550, Nourish 1016, Instinct 422, BoomBloomProjectile 389, InstinctRecast 34, Surprise 2; MrStumpyThrow 355 drives MrStumpy/HealthfulBarkMrStumpy (scripted); ForceOfNatureChannel 62 drives ForceOfNatureProjectile (scripted); GustBuff 25 and ForestSanctuaryThrow 8 are exceptions.",
        "Thwack: Damage 10 + EnergyGain 7 (characters only; hits on RiteOfMap objects give no energy). Light Thwack never knocks back (its inherited KnockbackRange 0.5 is unused: 0/114 with it); ThwackHeavy (AppliesDebuff) knocks back 0.5/0.25 along Direction (0.08 m median with input influence), applies Slow DebuffFactor 0.4 for 1.5 s, and with WeakeningPitch Weaken 0.3. Knockbacks also land on ArenaDummy and RiteOfMap objects.",
        "Empower (NaturesPresence HealthfulBarkBuff, EmpowerFactor 0.3; applied at the Hop end to Blossom, allies within Radius 2 and allied MrStumpy objects): the holder's damage on characters is x1.3 (Thwack 13; objects take plain damage) and its heals are raised additively by 0.3 per empowered source (Blossom and an empowered MrStumpy: Stumpy tick 6 -> 9.6). Support stat = effective heal + base x factor once more (the bonus credited to the Empower provider), not capped by the receiver's room (Nourish 12 at room 6.6: Support 10.2 = 6.6 + 3.6); no credit for heals on a MrStumpy.",
        "Receiver healing reductions combine additively with Empower: Oldur's SandsOfTimeBuff with Dehydration (IncomingHealingReduction 0.25: Nourish 12 x (1 + 0.3 - 0.25) = 12.6; HoT 2 x 0.75 = 1.5) and Lucie's ToxicBoltDebuff with WeakeningToxic (0.2: 14 x 0.8 = 11.2). Rites of every champion are tracked (BattleriteStateSystem) to resolve them.",
        "Nourish (AOEProjectile): heals only the nearest ally (champion or allied Living object such as MrStumpy) within Radius 1.6 (+SpellCollisionRadius) of TargetPosition, on the host's removal tick: HealAmount 12 (+Kindhearted 2 only for allies other than Blossom) + NourishBuff; energy = floor(EnergyGain 5 x effective heal / HealAmount), champions only (floor 96.69 vs round 96.53 vs ceil 96.37). Sharing rite: a Nourish on a MrStumpy also heals allied champions within the tree's Radius 3.3 for the same amount (no buff).",
        "NourishBuff: Healing 8 (+Kindhearted HealOverTime 4) split over TickCount 4 at (k+1) x 6/4 s (KitTicks.Due, skip spawn tick); replaced re-applications reset (Replaced payload). MrStumpy / HealthfulBarkMrStumpy: InitialHealing 12 on spawn and Healing 30 / 5 ticks to allies within Radius 3.3 (other trees included, not itself); HealthfulBark's BonusHealing is not added to ticks (6 observed); a killed tree stops.",
        "Boom Bloom: projectile hit Damage 15 + EnergyGain 10 + knockback 1/0.2 (0.02 m median); the flight end spawns BoomBloom at the hit target's position (302/319 within 0.15 m; at the projectile position only 116/319) or at the range end; BoomBloom removal (Duration 1.1) stuns enemies within Radius 2.65 for 0.8 s (+Pollen 0.5 = 1.3). FarewellGift: LesserBoomBloom at the Hop start pose (8/8), Stun 0.8 s within Radius 2.",
        "Dance of the Dryads: ForceOfNatureProjectile pierces (Projectile component PierceHits + the removal's Target/LastTargetHit): Damage 20 (+Crescendo 8), Weaken 0.5 / 2 s, knockback 0.25 s along Direction whose distance falls linearly with the distance travelled from KnockbackMaxRange 1.5 to KnockbackMinRange 0.3 at Range, floored at MinKnockbackRange 0.5 (98/101 within 0.35 m; constant 1.5: 23/101).",
        "Hop (Instinct): the dash end applies InstinctStealth 1.5 s (Cautious: InstinctStealthCautious 3 s) when YieldStealth; InstinctRecast (HopAndSkip, YieldStealth False) gives none.",
        "Open: RefreshingSeed Haste (98 spawns, Duration 2, on Blossom, allies and trees) is not on the MrStumpy spawn tick (0/102) - trigger rule unknown; GustBuff pushes (Knockback 0.35-0.8 s scaled, ~150 spawns) and reflects are not scripted; ForestSanctuaryBuff (13) not scripted; Support +3.6 beyond the model on Stumpy ticks while Blossom is in Cautious stealth; '(none predicted)' Support/Damage/Energy rises are mostly warm-up dummy hits and heals whose objects or targets are not visible to the recorder, and Weaken on Blossom halving her Stumpy's heal (t5467).",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Effects/Vitals: a healing fold - source factors (Empower EmpowerFactor on the healer and on a healing object) and receiver reductions (Dehydration IncomingHealingReduction, WeakeningToxic, Weaken) combine additively: amount x (1 + sum source - sum receiver). BlossomData.Heal does it by hand; Oldur/Lucie/Ulric kits each copy part of it.",
        "Vitals: the Support stat credits Empower's bonus (base x EmpowerFactor) once more to the Empower provider, uncapped by the receiver's room, champions only. Hosts need a 'support credit' channel (KitEffect Heal Payload EmpowerBonus here) or a Vitals rule.",
        "KitApi: an 'OnHolderDealtDamage / OnHolderHealed' hook for buffs (Empower credit for allied damage/heals goes to the provider's Support); today '(none predicted)' Support rises include them.",
        "Components/ProjectileRules: hosts must report piercing hits (ForceOfNatureProjectile) as OnHit per target from Projectile.PierceHits; KitObject.Component should be the live Projectile (BoomBloom spawn, Dryads knockback travel).",
        "Movement/KnockbackRules: ForceOfNatureProjectile distance = max(MinKnockbackRange, lerp(KnockbackMaxRange, KnockbackMinRange, travel/Range)) (VariableRange today returns MaxRange); light Thwack's inherited KnockbackType/Range must not knock back (NoKnockback entry, like MalevolentSpiritSecond).",
        "Strikes/AOEProjectile: Nourish target selection is nearest ally incl. allied Living objects (MrStumpy) within Radius; same family as Lucie's HealingPotion - a shared AOEProjectile 'single nearest ally' rule would replace both kit copies.",
        "Gate tooling: a shared v409 replay-world helper (schema = NetworkSchema.LoadClient(data/v409, GameplayVersion 409), replay search over ClientReplays + Old\\409\\ClientReplays) so the 18 v409-only champions' gates do not each re-implement it.",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>(); int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(';');
            var keys = T.C.Keys.Where(k => prefixes.Any(p => k.StartsWith(p + "|", StringComparison.Ordinal))).Distinct().ToList();
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string st = n == 0 ? row[2] + ", no v409 checks" : (100.0 * p2 / n >= 95 ? row[2] + ", gated" : row[2] + ", partial");
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", st }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(26) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        foreach (var kv in T.C) Out.WriteLine("  check " + kv.Key + " " + kv.Value[1] + "/" + kv.Value[0]);
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = BlossomKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(BlossomKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Blossom kit scripts (dataserver/Kits/Blossom; retail folder Characters\\Druid) replay-seeded against every v409 recording with a Druid (no v410 recording has one; v409 gameplay = v410, only SharedSeason* types differ). Replays decoded with dataserver/data/v409 (NetworkStructure.bin + Gameplay.go.bin); constants from the v410 retail catalog. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed (pierce hits from the component); hits use the recorded removal Target." },
            { "summary", new Dictionary<string, object> { { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "releases", Releases }, { "castObjectSpawns", CastObjectSpawns },
            { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table },
            { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] } }).ToList() },
            { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "note", r[2] } }).ToList() },
            { "checks", T.Json() }, { "distributions", dist }, { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes (they count in allAttributed, not in the kit table). recall:* rows count recorded Blossom-owned spawns explained by a prediction on the same tick." } };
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
