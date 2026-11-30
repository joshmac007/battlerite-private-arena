// JamilaGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...] [--data <v409 dir>]
// Replay-seeded gate for the Jamila kit scripts (Kits/Jamila/JamilaKit.cs; retail folder Characters\Stalker, champion type Stalker 1661996559).
// Jamila has no v410 recording: the evidence is the 7 v409 recordings with a Stalker, decoded with the v409 schema in dataserver/data/v409
// (NetworkStructure.bin + Gameplay.go.bin). v409 -> v410 changes only SharedSeason* types (Data host - v409 round trip.json), so the v410 retail
// catalog supplies the constants. Same host model as BlossomGate: the gate mirrors the recorded world tick by tick, creates a KitObject for every
// Jamila-owned object a script drives (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like
// MatchSim would, and compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : predicted Damage by Jamila vs her Damage stat rise
//   energy   : predicted EnergyGain vs her Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted effective heals vs her Support stat rise
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, knockback TargetPosition) vs recorded Jamila-owned buff spawns
//   spawns   : predicted Spawn (TasteOfBlood / BloodKunai returns) vs recorded owned spawns (type, position)
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded (ShadowStar bounces scored apart)
// Host events: melee hits = the recorded TargetsHit list (one OnHit per entry; AssassinsCut lists a target once per blade); projectile hits =
// recorded removal Target / LastTargetHit, Hook Shot = the HookShotDash spawned that tick (TargetHit); dash contacts (Elusive Strike, wall jump,
// Quick Strike, Puncturing Strike) = the dasher's step this tick within Radius (FakeRadius) + SpellCollisionRadius of an enemy (piercing: each enemy
// once per dash, after PreWaitTime); PhantomShadowDash = its removal on Target; releases = AbilityCastCount steps attributed to CastingAbilityType.
// Report: outputs/Data host - Jamila kit gate.json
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
using DataHost.Kits.Jamila;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class JamilaGate
{
    static TextWriter Out;
    static readonly string[] V409 = { "240325-061509", "240402-044051", "240724-043212", "240724-051532", "250714-050343", "250728-061428", "250729-183454" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;
    const int ReplacedPayload = 236468642, RangeEnd = -1913042087, WallPayload = -659385717;
    const string Champion = "Stalker";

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
    static List<EntityId> Hits(EntityState e) { var it = e.GetItems("TargetsHit"); var l = new List<EntityId>(); if (it == null) return l; foreach (var x in it) { if (x == null) continue; var id = ParseId(x.ToString()); if (id.HasValue) l.Add(id.Value); } return l; }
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
        if (LogPrefix != null && (obj + "|" + check).StartsWith(LogPrefix, StringComparison.Ordinal)) Out.WriteLine("CHK " + (pass ? "pass " : "FAIL ") + obj + "|" + check + " " + Rec + " " + detail);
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
        public Vector2 Pos, PrevPos; public bool HasPos, HasPrev;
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
        public int PierceSeen; public Dictionary<EntityId, int> MeleeSeen; public HashSet<EntityId> Contacts;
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
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Jamila kit gate.json");

        var schema = NetworkSchema.LoadClient(dataDir, new NetworkSchemaOptions { GameplayVersion = 409 });
        Out.WriteLine("v409 schema " + schema.NumTypes + " types from " + dataDir);
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        JamilaKit.Install(cat);
        var D = JamilaKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(JamilaData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var abilityCast = new Dictionary<int, int>();   // ability -> cast object
        foreach (var t in cat.Types.Where(t => kitTypes.Contains(t.Id) && t.Is("Ability"))) { int co = t.TypeId("CastObject"); if (co != 0) abilityCast[t.Id] = co; }
        var replayInfo = new List<object>();

        foreach (var rn in replays)
        {
            Pending = new List<PendingContact>();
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
            var chars = new Dictionary<EntityId, Char>(); var jamila = new HashSet<EntityId>();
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
                        if (e.TypeName == Champion) jamila.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (jamila.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null) continue;   // every champion (enemy rites: Dehydration)
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                // releases: AbilityCastCount steps on Jamila (spec R2), attributed to CastingAbilityType
                foreach (var b in jamila)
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
                    if (jamila.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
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
                foreach (var l in live.Values.ToList()) if (l.O != null) { int n0 = ctx.Effects.Count; ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); if (DiagPs && l.Type == "PhantomStrikeChannel") { var tv = ctx.Views.FirstOrDefault(v => v.Id == l.O.Target); Out.WriteLine("PS t" + t.Number + " tick " + l.Type + " age " + (t.Ms - l.O.SpawnMillis) + " effects " + (ctx.Effects.Count - n0 - 1) + " ticks " + KitTicks.Done(l.O) + " targetView " + (tv.Id == l.O.Target) + " tteam " + tv.Team + " oteam " + l.O.Team + " dead " + tv.IsDead + " unhit " + tv.IsUnHitable); } }
                // 2. new objects: OnSpawn + OnTick
                foreach (var e in spawnedOwned)
                {
                    var type = cat.Get(e.TypeId); if (type == null) continue;
                    var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (ProjectileDef.IsProjectileFamily(type) && kitTypes.Contains(e.TypeId) && !type.Is("AOEProjectile")) StartFlight(e, type, champ, t.Ms, live);
                    if (DiagPs && e.TypeName == "HookShotDash") { var hs = Vec(e, "StartPosition"); var ht = Vec(e, "TargetPosition"); var th = Ref(e, "TargetHit"); Char tc2; Out.WriteLine("HD t" + t.Number + " dur " + F(e, "Duration", -1) + " len " + (hs.HasValue && ht.HasValue ? V2.Dist(hs.Value, ht.Value).ToString("0.00") : "?") + " tgtDist " + (th.HasValue && chars.TryGetValue(th.Value, out tc2) && hs.HasValue ? V2.Dist(hs.Value, CurrentPos(tc2)).ToString("0.00") : "?") + " tgt " + th + " " + (th.HasValue && chars.TryGetValue(th.Value, out tc2) ? tc2.E.TypeName : "")); }
                    if (DiagPs && e.TypeName.StartsWith("Phantom")) Out.WriteLine("PS t" + t.Number + " spawn " + e.TypeName + " script " + (s != null) + " owner " + champ + " team " + F(e, "Team", -1) + " target " + Ref(e, "Target"));
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++; if (l.P != null) ko.Component = l.P;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts: melee hit lists (recorded seed), projectile flights (component) + recorded hits, dash body contacts
                foreach (var pc in Pending.Where(x => x.Tick <= t.Number).ToList())
                {
                    Pending.Remove(pc); var view = ctx.Views.FirstOrDefault(v => v.Id == pc.Target);
                    if (view.Id == pc.Target && !view.IsDead) { ctx.Effects.Add(Marker(pc.L)); pc.L.S.OnHit(ctx, pc.L.O, view, pc.At); }
                }
                foreach (var l in live.Values.ToList())
                {
                    if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                    if (l.O == null) continue;
                    if (MeleeDef.IsMelee(l.O.Type) && (t.Spawned.Contains(l.E) || t.Updated.Contains(l.E)))
                    {
                        if (l.MeleeSeen == null) l.MeleeSeen = new Dictionary<EntityId, int>();
                        foreach (var g in Hits(l.E).GroupBy(x => x))
                        {
                            int seen; l.MeleeSeen.TryGetValue(g.Key, out seen); int want = MeleeHitPerEntry ? g.Count() : 1;
                            var view = ctx.Views.FirstOrDefault(v => v.Id == g.Key);
                            for (; seen < want; seen++) { if (view.Id != g.Key) continue; ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position); }
                            l.MeleeSeen[g.Key] = seen;
                        }
                    }
                    if (DashContactTypes.Contains(l.Type))
                    {
                        Char mc; if (!chars.TryGetValue(l.O.Target, out mc) || !mc.HasPos) continue;
                        float pre = l.O.Type.Single("PreWaitTime", 0);
                        float dur = l.O.State.Float("Duration", l.O.Type.Single("Duration")) + pre;
                        float age = (t.Ms - l.O.SpawnMillis) / 1000f;
                        if (age + 0.001f < pre || age > dur + 0.035f) continue;
                        var a0 = mc.Pos; var b0 = CurrentPos(mc);
                        float r = l.O.Type.Single("Radius", 0); if (r <= 0) r = l.O.Type.Single("FakeRadius", 1f); float[] rule; if (!DashRules.TryGetValue(l.Type, out rule)) rule = new[] { 1f, 0 };
                        r *= rule[0] * DashRadiusScale; int delay = DashContactDelay >= 0 ? DashContactDelay : (int)rule[1];
                        if (l.Contacts == null) l.Contacts = new HashSet<EntityId>();
                        var ab = b0 - a0; float L2 = V2.Dot(ab, ab);
                        foreach (var c in ctx.Views.OrderBy(v => L2 > 0 ? V2.Dot(v.Position - a0, ab) : 0).ToList())
                        {
                            if (c.Id == l.O.Target || c.IsDead || c.IsUnHitable || c.Team == l.O.Team || l.Contacts.Contains(c.Id)) continue;
                            float tt = L2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(c.Position - a0, ab) / L2)) : 0;
                            if (V2.Dist(a0 + ab * tt, c.Position) > r + c.SpellCollisionRadius) continue;
                            l.Contacts.Add(c.Id);
                            if (delay > 0) Pending.Add(new PendingContact { L = l, Target = c.Id, At = a0 + ab * tt, Tick = t.Number + delay });
                            else { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, c, a0 + ab * tt); }
                        }
                    }
                }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    EntityId? tid = null;
                    var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target") ?? rem.Fields.FirstOrDefault(f => f.Name == "LastTargetHit"); if (tf != null) tid = RefField(tf);
                    if (tid == null && l.P != null && l.Type.StartsWith("HookShot", StringComparison.Ordinal))
                    {   // Hook Shot hit: the removal carries no Target; the HookShotDash spawned this tick names it (TargetHit)
                        var hd = spawnedOwned.FirstOrDefault(e => e.TypeName == "HookShotDash" && owned[Id(e)] == l.Owner); if (hd != null) tid = Ref(hd, "TargetHit");
                    }
                    if (tid == null && l.Type == "PhantomShadowDash" && l.O != null) tid = l.O.Target;
                    if (l.P != null) ScoreFlight(l, rem, t, chars, tid);
                    if (l.O == null || tid == null) continue;
                    if (l.P == null && l.Type != "PhantomShadowDash") continue;
                    var view = ctx.Views.FirstOrDefault(v => v.Id == tid.Value);
                    Vector2 at = l.P != null ? l.P.Position : view.Position;
                    if (l.Type == "PhantomShadowDash") foreach (var cc in chars.Values) if (cc.E.TypeName == "PhantomShadow" && owned.ContainsKey(cc.Id) && owned[cc.Id] == l.Owner && cc.HasPos) at = CurrentPos(cc);
                    if (view.Id == tid.Value) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, at); }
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
                Compare(ctx, t, jamila, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
            Out.WriteLine(rn + ": Stalker " + string.Join(",", jamila) + " ticks " + ticks + " releases " + releases + " scripted objects " + objects + (map == null ? " (no map)" : ""));
            if (jamila.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "folder", Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))) + "\\" + Path.GetFileName(Path.GetDirectoryName(file)) }, { "gameplayVersion", hdr.GameplayVersion }, { "matchType", hdr.MatchType }, { "stalker", jamila.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "releases", releases }, { "scriptedObjects", objects },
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
        var f = typeof(JamilaKit.Measured).GetField(p[0]) ?? typeof(JamilaGate).GetField(p[0], System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else if (f.FieldType == typeof(int)) f.SetValue(null, int.Parse(p[1], Inv));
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
            if (c.HasPos) { c.PrevPos = c.Pos; c.HasPrev = true; }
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
        string key = l.Type + (Ref(l.E, "FiredFrom") != null ? " bounce" : "");
        bool range = rem.Fields.Any(f => f.Hash == RangeEnd);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : "other";
        if (l.P.Def.Piercing && isChar) kind = "lastTarget";
        if (kind == "other" || kind == "lastTarget") { Check(key, "flight:" + kind + "(consistent)", pr == null || pr.Millis >= t.Ms || kind == "lastTarget", "t" + t.Number + " predicted " + pr + " payload " + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString()))); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : pr.Kind == RemovalKind.RangeEnd);
        Check(key, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // ------------------------------------------------------------ comparison
    /// <summary>Gate-side host rules (measured; variants with --variant): one OnHit per TargetsHit entry (AssassinsCut lists a target once per
    /// blade); dash body contact radius scale.</summary>
    static bool MeleeHitPerEntry = false;
    static float DashRadiusScale = 1f;
    /// <summary>Dash body contacts found on this tick's step take effect DashContactDelay ticks later (measured 1: the recorded damage / debuff
    /// follows the step that reaches the target by one tick).</summary>
    static int DashContactDelay = -1;   // -1 = per type (DashRules); 0/1 overrides every type
    /// <summary>Per-type dash contact rule measured on the recorded consequences (radius scale of Radius/FakeRadius, delay ticks). The recorded
    /// dasher poses are ~0.5 m apart per tick, so this is a host approximation (open: a Displacement-sampled contact test).</summary>
    static readonly Dictionary<string, float[]> DashRules = new Dictionary<string, float[]>(StringComparer.Ordinal) {
        { "ElusiveStrikeCharged", new[] { 0.6f, 0 } }, { "ElusiveStrikeChargedExtended", new[] { 0.6f, 0 } }, { "ElusiveStrikeWall2", new[] { 1f, 0 } },
        { "ElusiveStrikeWall2Extended", new[] { 1f, 0 } }, { "QuickStrike", new[] { 0.7f, 1 } }, { "PuncturingStrike", new[] { 1f, 0 } }, { "PuncturingStrikeReturn", new[] { 1f, 0 } } };
    sealed class PendingContact { public Live L; public EntityId Target; public Vector2 At; public int Tick; }
    static List<PendingContact> Pending;   // created in Run (retail types load after RetailBoot)
    static readonly HashSet<string> DashContactTypes = new HashSet<string>(StringComparer.Ordinal) { "ElusiveStrikeCharged", "ElusiveStrikeChargedExtended", "ElusiveStrikeWall2",
        "ElusiveStrikeWall2Extended", "QuickStrike", "PuncturingStrike", "PuncturingStrikeReturn" };
    static readonly HashSet<string> NotPredicted = new HashSet<string>(StringComparer.Ordinal) { "ShadowStalkTrance", "ElusiveStrikeCharged", "ElusiveStrikeChargedExtended",
        "ElusiveStrikeWall2", "ElusiveStrikeWall2Extended", "HookShotDash", "QuickStrike", "PuncturingStrike", "PuncturingStrikeReturn", "PuncturingHideHudBuff", "RecastBuff",
        "PhantomShadowDash", "PhantomStrikeChannel", "ShadowDoubleFly", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "ArenaJumpPadSkyDive",
        "EffectEventSpell", "LinkEffectEventSpell", "VoiceOverEffectEvent" };
    static readonly HashSet<string> SpawnRecall = new HashSet<string>(StringComparer.Ordinal) { "TasteOfBloodReturnProjectile", "BloodKunaiReturnProjectile" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> jamila, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, JamilaData D, Dictionary<EntityState, Live> live)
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

        foreach (var a in jamila)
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
                    ef.Duration = ef.Amount > 0 ? ef.Amount + bonus : ef.Amount;
                }
                if (ef.Kind == KitEffectKind.Energy && ef.Note == "ScaleByHealed" && ef.Duration > 0)
                {
                    var srcObj = ef.Cause;
                    var heal = effList.FirstOrDefault(h => h.kv.Value.Kind == KitEffectKind.Heal && h.kv.Value.Cause == srcObj);
                    double healed = heal != null ? healEff[heal.i] : ef.Duration;
                    double raw = ef.Amount * healed / ef.Duration; int mode = 0;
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
                    if (spec != null && tk != null && ef.Note != "pull")   // a pull is not a push: no input influence rule
                    {
                        var sp2 = new KnockbackSpec { Type = spec.Type, Def = spec.Def, From = spec.From, MoveFactor = spec.MoveFactor, Range = ef.Amount, Duration = ef.Duration, Influence = spec.Influence, CanCastAbilities = spec.CanCastAbilities };
                        var hit = new KnockbackHit { TargetPos = p0, OwnerPos = p0 - ef.Direction, SourceCenter = p0 - ef.Direction, SourceDirection = ef.Direction, OwnerAim = ef.Direction,
                            InputDirection = Vec(tk.E, "InputDirection") ?? default(Vector2), MovementSpeed = (float)F(tk.E, "MovementSpeed", 0) };
                        Vector2 kdir; float kdur; KnockbackRules.Plan(sp2, hit, out want, out kdur, out kdir);
                    }
                    Measure(kv.Key + " knockback TargetPosition error without input influence (m)", V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount));
                    double err = V2.Dist(tp.Value, want); Measure(kv.Key + " knockback TargetPosition error (m)", err);
                    Measure(kv.Key + " knockback |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    if (DiagKb) Out.WriteLine("KB " + kv.Key + " t" + t.Number + " p0 " + p0 + " TP " + tp.Value + " |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00") + " predicted " + ef.Amount.ToString("0.00") + " dur " + F(m, "Duration", -1) + "/" + ef.Duration.ToString("0.00") + " src " + (chars.ContainsKey(ef.Source) ? CurrentPos(chars[ef.Source]).ToString() : "?"));
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00") + " |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || NotPredicted.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType"); if (ab == 0) continue;   // arena equipment / items (no ability)
            RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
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
            Check(kv.Key, "spawn:" + sname, m != null, "t" + t.Number + " predicted " + sname + " at " + ef.Position + " (" + ef.Note + " target " + CharType(chars, ef.Target) + "); recorded owned spawns: " + string.Join(",", spawnedOwned.Select(e => e.TypeName)));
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
        var emp = 0;
        Func<Char, string> star = x => { List<KitBuffView> l; return DiagBuffs != null && DiagBuffs.TryGetValue(x.Id, out l) && l.Any(b => b.TypeId == emp) ? "*" : ""; };
        return string.Join(" ", chars.Values.Where(x => x.Team == team && !double.IsNaN(x.Health)).Select(x => new { x, d = F(x.E, "Health", x.Health) - x.Health, dd = x.DmgPrev >= 0 ? F(x.E, "Damage", x.DmgPrev) - x.DmgPrev : 0 }).Where(z => Math.Abs(z.d) > 0.01 || z.dd > 0.01)
            .Select(z => z.x.Id + "(" + z.x.E.TypeName + star(z.x) + BuffNames(z.x.Id) + ")" + (z.d > 0 ? "+" : "") + z.d.ToString("0.##") + "/room" + (z.x.MaxRecovery - z.x.Health).ToString("0.#") + (z.dd > 0.01 ? " dmg+" + z.dd.ToString("0.##") : "")));
    }
    static string LogPrefix = Environment.GetEnvironmentVariable("JAMILA_LOG");
    static bool DiagPs = Environment.GetEnvironmentVariable("JAMILA_DIAG_PS") == "1";
    static bool DiagKb = Environment.GetEnvironmentVariable("JAMILA_DIAG_KB") == "1";
    static Dictionary<EntityId, List<KitBuffView>> DiagBuffs; static RetailCatalog DiagCat;
    static string BuffNames(EntityId id) { List<KitBuffView> l; if (DiagBuffs == null || !DiagBuffs.TryGetValue(id, out l) || l.Count == 0) return ""; return "{" + string.Join(",", l.Select(b => Name(DiagCat, b.TypeId))) + "}"; }
    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefixes (';')
        new[]{"AssassinsCut","Strikes","script","melee hit list; per TargetsHit entry (two blades) Damage 6 + EnergyGain 3 (characters)","AssassinsCut"},
        new[]{"AssassinsCutSecond","Strikes","script","same script (inherits Damage 6 / EnergyGain 3)","AssassinsCutSecond"},
        new[]{"AssassinsCutThird","Strikes","script","same script (inherits Damage 6 / EnergyGain 3)","AssassinsCutThird"},
        new[]{"AssassinsCutFourth","Strikes","script","finisher Radius 2.3 / Angle 110: Damage 16 + EnergyGain 5","AssassinsCutFourth"},
        new[]{"ShadowStar","Projectile","script","BouncingProjectile: hit k DamageList 20/14/8 (DeadlyStar 21/15/9) + EnergyGain 4, Slow 0.3 / 1.5 s (+BurdeningWounds 2); TasteOfBlood return","ShadowStar;recall:Slow"},
        new[]{"TasteOfBloodReturnProjectile","Effects","script","rite TasteOfBlood: homing return; arrival heals HealingList 6/8/10 by bounce","TasteOfBloodReturnProjectile;recall:spawn TasteOfBloodReturnProjectile"},
        new[]{"BloodKunai","Projectile","script","EX: Damage 8, Weaken 0.5 / 2 s, return projectile","BloodKunai;recall:Weaken"},
        new[]{"BloodKunaiReturnProjectile","Effects","script","return heals Healing 20","BloodKunaiReturnProjectile;recall:spawn BloodKunaiReturnProjectile"},
        new[]{"HookShotProjectile","Projectile","script","flight; hit Damage 8 + EnergyGain 3 (+PowerHook 2-6); pull Knockback toward Jamila; HookShotDash by the host","HookShotProjectile;recall:Knockback"},
        new[]{"HookShotExtendedProjectile","Projectile","script","FiringMechanism variant (Range 10.8); same script","HookShotExtendedProjectile"},
        new[]{"HookShotDash","Movement","script","dash to TargetHit; end: MomentumStrike Immobilize 0.8 s (+BonusDamage 2)","HookShotDash;recall:Immobilize"},
        new[]{"ElusiveStrikeCharged","Movement","script","charged piercing dash; contact MinDamage 12..MaxDamage 20 by Duration charge + EnergyGain 4; Cripple GradualSlow 2 s","ElusiveStrikeCharged;recall:GradualSlow"},
        new[]{"ElusiveStrikeChargedExtended","Movement","script","PushOff variant (Range 10.625, Duration 0.65); same script","ElusiveStrikeChargedExtended"},
        new[]{"ElusiveStrikeWall2","Movement","script","wall jump after PreWaitTime 0.75: contact EnergyGain 4 + Incapacitate 2 s (+Cripple 0.5)","ElusiveStrikeWall2;recall:Incapacitate"},
        new[]{"ElusiveStrikeWall2Extended","Movement","script","PushOff wall jump variant; same script","ElusiveStrikeWall2Extended"},
        new[]{"QuickStrike","Movement","script","rite QuickStrike recast: melee dash; Damage 6 (x0.5 per earlier hit) + EnergyGain 3, QuickStrikePhantomCutBuff, knockback 1.4/0.2","QuickStrike;recall:QuickStrikePhantomCutBuff"},
        new[]{"PuncturingStrike","Movement","script","EX dash: Damage 12 + EnergyGain 4, GradualSlow 1.5 s (2 casts)","PuncturingStrike"},
        new[]{"ShadowStalkTrance","Effects","script","Trance counter; counter: ShadowStalkStealth + ShadowStalkImmaterialBuff (+CrimsonBlur GradualHaste, ShroudOfShadows)","ShadowStalkTrance;recall:ShadowStalkStealth;recall:ShadowStalkImmaterialBuff;recall:GradualHaste;recall:ShroudOfShadowsBuff"},
        new[]{"ShadowStrike","Strikes","script","stealth melee: Damage 14 + EnergyGain 4, PhantomCutBuff; DrawingBlood heal 13","ShadowStrike;recall:PhantomCutBuff"},
        new[]{"PhantomCutBuff","Effects","script","debuff 2 s; Duration end: Damage 22 (+PhantomBlades 9) to the holder","PhantomCutBuff;QuickStrikePhantomCutBuff"},
        new[]{"DeadlyBlow","Strikes","script","melee Radius 2.4: Damage 20 (+GoingForTheThroat 6), Stun 0.25 s (+0.35)","DeadlyBlow;recall:Stun"},
        new[]{"PhantomShadowDash","Movement","script","ultimate clone dash to Target: Damage 18 + knockback 2.5/0.25 + PhantomCutBuff","PhantomShadowDash"},
        new[]{"PhantomStrikeChannel","Effects","script","clone channel (buff on the clone): 5 ticks x Damage 4 over 0.7 s to enemies within Range 2.1 in front","PhantomStrikeChannel"},
    };
    static readonly string[][] RiteTable = {
        new[]{"DeadlyStarUpgrade","script","ShadowStarScript: DeadlyStarDamageList"},
        new[]{"BurdeningWoundsUpgrade","script","ShadowStarScript: Slow +BonusDuration"},
        new[]{"TasteOfBloodUpgrade","script","ShadowStarScript spawns TasteOfBloodReturnProjectile; TasteOfBloodReturnScript heals HealingList[bounce]"},
        new[]{"GoingForTheThroatUpgrade","script","DeadlyBlowScript +BonusDamage, Stun +BonusDuration (CooldownReduction: cast pipeline)"},
        new[]{"CrimsonBlurUpgrade","script","TranceScript: GradualHaste HasteFactor 0.7 BuffDuration 1 on counter"},
        new[]{"ShroudOfShadowsUpgrade","script","TranceScript: ShroudOfShadowsBuff Duration 2.5 on counter"},
        new[]{"DrawingBloodUpgrade","script","ShadowStrikeScript: heal Healing 13 on hit"},
        new[]{"PhantomBladesUpgrade","script","PhantomCutScript +BonusDamage"},
        new[]{"CrippleUpgrade","script","ElusiveStrikeScript GradualSlow; ElusiveWallScript Incapacitate +BonusDuration"},
        new[]{"MomentumStrikeUpgrade","script","HookShotDashScript: Immobilize DebuffDuration + BonusDamage"},
        new[]{"PowerHookUpgrade","script","HookShotScript +MinDamage..MaxDamage by travel"},
        new[]{"QuickStrikeUpgrade","generic","recast slot QuickStrikeAbility (cast pipeline / Rites engine); QuickStrike dash scripted"},
        new[]{"PushOffUpgrade","generic","ability swap to ElusiveStrikeChargedExtendedAbility (Rites engine)"},
        new[]{"FiringMechanismUpgrade","generic","ability swap to HookShotExtendedAbility (Rites engine)"},
        new[]{"ElusiveStarsUpgrade","generic","Shadow Star CooldownReduction 1.5 on Elusive Strike (cast pipeline)"},
        new[]{"AgileShadowUpgrade","exception","stealth BonusDuration / AgeModifier (not scripted)"},
        new[]{"BladeSwirlUpgrade","exception","BladeSwirl buff on counter (not scripted)"},
        new[]{"DeceptiveMomentumUpgrade","exception","damage reduction during Hook Shot (Effects fold)"},
        new[]{"ShadowDoubleUpgrade","exception","Phantom Shadow recast swap (ShadowDoubleFly travel; not scripted)"},
    };
    static readonly string[][] OtherObjects = {
        new[]{"Stalker","champion","Jamila (ledger 1661996559)"},
        new[]{"AssassinsCutAbility..FourthAbility, ShadowStarAbility, ElusiveStrikeChargedAbility, ShadowStalkAbility, ShadowStrikeAbility, HookShotAbility, DeadlyBlowAbility, PhantomShadowAbility, BloodKunaiAbility, PuncturingStrikeAbility, QuickStrikeAbility","Cast","ability rows: release timing / energy / cooldown by the Cast library; not kit scripts"},
        new[]{"PhantomShadow","Effects","clone Living object (Destructible, Duration 4.5, AI chase): spawned by the cast pipeline; its dash / channel are scripted"},
        new[]{"ShadowStalkStealth, ShadowStalkImmaterialBuff, PuncturingHideHudBuff, RecastBuff","Effects","plain buffs (data)"},
        new[]{"StalkerExtraEffects","(none)","champion component (client effects)"},
    };
    /// <summary>Measured alternatives (one switch flipped, serial runs, 2026-11-29): kit-table rate / rate with unpredicted stat rises counted as
    /// failures. Defaults: 92.16 / 86.34.</summary>
    static readonly string[][] SwitchAlternatives = {
        new[]{"MeleeHitPerEntry(gate)=true","73.90 / 69.18","AssassinsCut lists a target once per blade; one hit per target"},
        new[]{"HookDamageOnProjectile=false","91.69 / 83.42","Damage 8 + EnergyGain 3 land on the projectile hit"},
        new[]{"HookDashStrikes=false","92.23 / 84.40","the HookShotDash end strikes again (Damage 8 (+MomentumStrike 2) + EnergyGain 3)"},
        new[]{"HookStrikeOnReach=false","90.84 / 84.84","the strike lands on the tick Jamila reaches StrikeRange + radii (~2.2 m post-move)"},
        new[]{"HookStrikeLookAhead=true","89.33 / 82.43","else at age >= Duration - 10 ms"},
        new[]{"PullOffsetFactor=1","88.87 / 83.24","pull = 0.5 x (distance - 2 x KnockbackRangeOffset)"},
        new[]{"PullDurationFloor=true","91.79 / 85.98","pull Duration = (pull + offset) x 0.11, not floored"},
        new[]{"DeadlyStarAddsBonus=false","90.12 / 84.38","Deadly Star = DamageList + BonusDamage 3 (23/17/11)"},
        new[]{"GftBonusDamage=true","91.83 / 86.02","Going for the Throat adds only Stun BonusDuration 0.35"},
        new[]{"DeadlyBlowHeals=false","92.01 / 85.89","Deadly Blow heals Jamila Healing 20"},
        new[]{"TasteOfBloodOnChainEnd=false","91.42 / 85.69","one return from the last hit of the chain"},
        new[]{"PhantomCutDamageOnExpiry=false","92.05 / 85.26","Phantom Cut deals Damage 22 at its Duration end"},
        new[]{"PhantomStrikeFrontOnly=true","91.97 / 86.14","Phantom Strike hits every enemy within Range of the clone"},
        new[]{"TranceStealthOnCounter=false","89.61 / 83.80","stealth + immaterial only on a counter"},
        new[]{"ElusiveDamageByCharge=false","91.85 / 86.03","MinDamage..MaxDamage by synced Duration"},
        new[]{"CrippleSlowsElusive=false","91.51 / 85.63","Cripple GradualSlow on Elusive Strike contacts"},
        new[]{"CrippleExtendsIncapacitate=false","91.29 / 85.51","Cripple +0.5 s on the wall-jump Incapacitate"},
        new[]{"WallJumpEnergy=false","92.49 / 85.69","wall-jump contacts give EnergyGain 4"},
        new[]{"EnergyOnCharactersOnly=false","90.28 / 84.66","no EnergyGain from Living objects"},
        new[]{"QuickStrikeKnockback=true","91.63 / 86.34*","no Quick Strike knockback recorded (0/34)"},
        new[]{"DashContactDelay(gate)=0 / =1 for all types","90.87 / 84.70 ; 86.58 / 79.38","per-type DashRules (radius scale, delay)"},
        new[]{"DashRadiusScale(gate)=1.2","91.10 / 85.22","1.0"},
    };
    static readonly List<string> Findings = new List<string> {
        "Jamila's retail folder is Characters\\Stalker (champion type Stalker 1661996559 = ledger id). No v410 recording has one; 7 installed v409 recordings do (240325-061509, 240402-044051, 240724-043212, 240724-051532, 250714-050343, 250728-061428, 250729-183454: 24 Stalker entities over the rounds, 1,972 attributed releases). Decoded with dataserver/data/v409; constants from the v410 RetailCatalog.",
        "Releases: AssassinsCut 453 / Second 346 / Third 255 / Fourth 194, ShadowStar 157, HookShot 107 (+Extended 43), ElusiveStrikeCharged 112 (+Extended 16), ShadowStalk 96, ShadowStrike 50, QuickStrike 45, DeadlyBlow 38, PhantomShadow 15, BloodKunai 4, PuncturingStrike 2 (+ Galopp/Mount 39). Every cast object is scripted except PhantomShadow (the clone object; its dash and channel are scripted).",
        "Assassin's Cut: AssassinsCut..Third (UseLineCollision, two blades) list a target twice in TargetsHit but hit once: Damage 6 + EnergyGain 3 (inherited); AssassinsCutFourth Damage 16 + EnergyGain 5. EnergyGain only from characters (champions/dummies), not Living objects.",
        "Shadow Star: each bounce is a new ShadowStar entity (FiredFrom = previous target, IsDelayingBounce, BounceDelay 0.2). Hit k: DamageList 20/14/8 + EnergyGain 4 + Slow 0.3 for 1.5 s (198/198 with Duration and SlowFactor). Deadly Star adds BonusDamage 3 to the base list (23/17/11), not DeadlyStarDamageList (21/15/9). The bounce index must be resolved at hit time (the bounce is created on the previous hit's tick). Taste of Blood: one TasteOfBloodReturnProjectile from the chain's last hit (no further enemy within BounceTargetingRange 4 or MaximumHits reached), healing HealingList[hits - 1] = 6/8/10 on arrival.",
        "Hook Shot: projectile hit Damage 8 + EnergyGain 3 (the removal has no Target: the HookShotDash spawned that tick names it in TargetHit). The target is pulled toward Jamila: Knockback distance = 0.5 x (distance - 2 x KnockbackRangeOffset 1) (TargetPosition 0.06 m median error, 98/99 within 0.35 m), Duration = (distance pulled + 1) x KnockbackDurationPerRange 0.11 (recorded at 0.01 precision). Jamila's HookShotDash then strikes again (Damage 8 + EnergyGain 3; Momentum Strike +2 and Immobilize 0.8 s) on the first tick her post-move distance to TargetHit is within StrikeRange 1.2 + both collision radii (~2.2 m), else at Duration - 10 ms.",
        "Elusive Strike: charged piercing dash; contact damage MinDamage 12 .. MaxDamage 20 by the synced Duration between MinDuration 0.35 and Duration 0.55/0.65 (exact to the 0.01 Duration precision: 12.1, 19.3, 18.4, 13.3 seen) + EnergyGain 4; Cripple: GradualSlow 2 s. A wall stop (Interrupted) creates ElusiveStrikeWall2: PreWaitTime 0.75 then a dash whose contacts give EnergyGain 4 + Incapacitate 2 s (+Cripple BonusDuration 0.5), no damage.",
        "Shadow Stalk: ShadowStalkTrance (Duration 1.2) ends by counter (payload 906806158) on 65 of 93 casts; only a counter grants ShadowStalkStealth 2.5 s + ShadowStalkImmaterialBuff 0.75 s. Shadow Strike (stealth M1): Damage 14 + EnergyGain 4 + PhantomCutBuff 2 s; Drawing Blood heals 13. Phantom Cut deals Damage 22 to the holder when it runs out (Duration removal), not on dispel.",
        "Deadly Blow: Damage 20 (Going for the Throat adds no damage, only Stun +0.35 s: 0.6 s recorded), Stun, and heals Jamila Healing 20 per cast that hits (Support +20).",
        "Phantom Shadow (ultimate): the clone (PhantomShadow, owned by Jamila) carries PhantomStrikeChannel as a buff on itself (Target = the clone, not the enemy): 5 ticks x Damage 4 over 0.7 s (KitTicks timing exact) to enemies within Range 2.1 of the clone. PhantomShadowDash (11 recorded) never produced a scored hit: its hits are not on the removal tick (open).",
        "Quick Strike (rite recast): contact Damage 6 + EnergyGain 3 + QuickStrikePhantomCutBuff; no knockback is ever recorded (0/34) despite KnockbackForce 1.4.",
        "Gate tooling: concurrent JamilaGate runs (6 at once) produced corrupted totals on some runs (about 1,250 passes lost with the same check count); every alternative rate above is from serial runs.",
        "Open: dash body contacts (Elusive Strike 65.6%, wall jump 80.4%, Quick Strike 66%) use recorded poses ~0.5 m apart per tick with per-type radius scale / delay; Hook pull Duration 42/65 within 0.006 s (distance estimated from pre-move poses); ShadowStar bounce flights are not modeled by the Projectile component (IsDelayingBounce / BounceDelay; 0/114 bounce hits, scored outside the kit table); PhantomShadowDash hit timing; Agile Shadow, Blade Swirl, Shroud of Shadows, Shadow Double not evidenced or not scripted; '(none predicted)' rises include equipment effects and objects outside the recorder's sight.",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Movement/Displacement: a contact helper that samples the dash path between ticks (PositionCurve, Radius/FakeRadius) and reports body contacts per tick, with the server's one-tick reporting rule, so hosts and gates stop testing recorded poses ~0.5 m apart (Elusive Strike, wall jump, Quick Strike, Puncturing Strike; also Raigon DragonPalm).",
        "Components/Projectile: BouncingProjectile support (IsDelayingBounce, BounceDelay, FiredFrom, MaximumHits, BounceTargetingRange, IgnoreCCdTargets): bounce flights are new entities that wait BounceDelay before moving. A 'chain index' (PreviousHits) on the projectile would remove the kit's (owner, target) bookkeeping for DamageList / HealingList.",
        "Movement/KnockbackRules: a Pull rule for HookShotProjectile (toward the owner, distance 0.5 x (d - 2 x KnockbackRangeOffset), Duration (pull + offset) x KnockbackDurationPerRange); the push input-influence rule must not apply to pulls (gate skips KnockbackRules.Plan for Note 'pull').",
        "KitApi (additive): a host event for Trance counters (OnNegated is the hook, but hosts pass removal reasons only); the Trance removal payload 906806158 should map to KitRemoveReason.Blocked in HOST-CONTRACT.md.",
        "Gate tooling: a shared v409 replay-world helper (as Blossom requested) plus a scoring rule that counts '(none predicted)' rises in the headline metric so switches cannot win by predicting less (added here as withUnpredicted*).",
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
        var scripts = JamilaKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(JamilaKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        measured["MeleeHitPerEntry(gate)"] = MeleeHitPerEntry; measured["DashRadiusScale(gate)"] = DashRadiusScale; measured["DashContactDelay(gate)"] = DashContactDelay; measured["DashRules(gate: radius scale, delay ticks)"] = DashRules.ToDictionary(kv => kv.Key, kv => (object)(kv.Value[0] + "/" + kv.Value[1]));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        // stat rises with no predicted cause count as failures here (switch evaluation: turning a prediction off cannot score better)
        Func<string, bool> scored = k => !k.StartsWith("(not visible", StringComparison.Ordinal) && !k.StartsWith("(target killed", StringComparison.Ordinal);
        int uN = T.C.Where(kv => scored(kv.Key)).Sum(kv => kv.Value[0]), uP = T.C.Where(kv => scored(kv.Key)).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Jamila kit scripts (dataserver/Kits/Jamila; retail folder Characters\\Stalker) replay-seeded against every v409 recording with a Stalker (7 recordings; no v410 recording has one; v409 gameplay = v410, only SharedSeason* types differ). Replays decoded with dataserver/data/v409 (NetworkStructure.bin + Gameplay.go.bin); constants from the v410 retail catalog. Effects predicted by the scripts are compared with the recorded server on the same tick. Melee hits use the recorded TargetsHit; flights use the Projectile component on the recorded spawn seed; projectile hits use the recorded removal Target (Hook Shot: HookShotDash TargetHit); dash contacts are the gate's swept-step test." },
            { "summary", new Dictionary<string, object> { { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) }, { "withUnpredictedChecks", uN }, { "withUnpredictedPass", uP }, { "withUnpredictedRate", Rate(uP, uN) } } },
            { "releases", Releases }, { "castObjectSpawns", CastObjectSpawns },
            { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table },
            { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] } }).ToList() },
            { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "note", r[2] } }).ToList() },
            { "checks", T.Json() }, { "distributions", dist }, { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests }, { "switchAlternatives", SwitchAlternatives.Select(r => (object)new Dictionary<string, object> { { "alternative", r[0] }, { "kitTable / withUnpredicted", r[1] }, { "default rule", r[2] } }).ToList() },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes (not in the kit table or allAttributed; counted as failures in withUnpredicted). recall:* rows count recorded Jamila-owned spawns (with an AbilityType) explained by a prediction on the same tick." } };
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%), with unpredicted rises " + uP + "/" + uN + " (" + Rate(uP, uN) + "%)");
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
