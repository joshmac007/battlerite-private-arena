// ShifuGate.exe [gameRoot] [out.json|-] [--replays a,b] [--replays-dir <dir>[,<dir>]] [--variant name=value ...] [--data <v409 dir>]
// 2026-11-30: reads every v409 AND v410 recording with the champion (v410 with the retail schema NetworkSchema.Default) plus any
// --replays-dir folder (e.g. a friend's recordings of the same matches: a recording of a match already counted replaces it only when its
// client played this champion, otherwise it is dropped; Kits/Tools/GateEvidence.cs). Report summary.byVersion = v409 / v410 / combined.
// Statements below that say "no v410 recording" predate this; the v410 evidence notes are in the report findings and dataserver/README.md.
// Replay-seeded gate for the Shifu kit scripts (Kits/Shifu/ShifuKit.cs; retail folder Characters\Spearmaster, champion type Spearmaster
// 763360732 = ledger id). Shifu has no v410 recording: the evidence is the 4 installed v409 recordings with a Spearmaster, decoded with the
// v409 schema in dataserver/data/v409 (NetworkStructure.bin + Gameplay.go.bin). v409 -> v410 changes only SharedSeason* types
// (Data host - v409 round trip.json), so the v410 retail catalog supplies the constants. Same host model as BlossomGate: the gate mirrors the
// recorded world tick by tick, creates a KitObject for every Shifu-owned object a script drives (state seeded from the synced spawn fields),
// calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved / OnNegated like MatchSim would, and compares the emitted KitEffects with what the
// original server did on the same tick:
//   damage   : predicted Damage by Shifu vs his Damage stat rise
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted effective heals (min(amount, MaxRecoveryHealth - Health)) vs his Support stat rise
//   rage     : predicted ChargeProgress "Rage" vs his synced Rage change (the scripts' Rage mirror)
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, knockback TargetPosition) vs recorded Shifu-owned buff spawns
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
// Host events: melee hits = the recorded TargetsHit lists (Strikes gate verifies them); Impale contacts = the recorded ImpactEffect
// EffectEventSpell (Effect = Impale.ImpactEffect, Target = the hit character) on the dash's last tick, with a geometric contact model
// measured beside it; projectile hits = recorded removal Target; Kunju triggers (OnNegated) = an enemy projectile removed with a reference
// to Shifu/the counter, or enemy melee whose TargetsHit gains Shifu, while KunjuBuff lives; releases = AbilityCastCount steps.
// Report: outputs/Data host - Shifu kit gate.json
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
using DataHost.Kits.Shifu;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class ShifuGate
{
    static TextWriter Out;
    static readonly string[] V409 = { "240325-061509", "240403-052448", "250714-051224", "251029-042822" };
    const int KunjuTriggerPayload = -436697301;
    const int WallHitPayload = -6723727;   // projectile wall contact (with contact point and normal fields)
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;
    const int ReplacedPayload = 236468642, RangeEnd = -1913042087, WallPayload = -659385717;
    const string Champion = "Spearmaster";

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
    static string Str(EntityState e, string f) { GameValue v; return e.TryGet(f, out v) ? v.ToString() : null; }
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
        public double Health = double.NaN, MaxRecovery = double.NaN, Energy, Damage, Support, Rage = double.NaN; public bool HaveStats; public Vector2? Aim;
        public HashSet<EntityId> HitBy = new HashSet<EntityId>();
        public bool Dead, UnHitable, Dummy; public int LastCastCount = -1; public double DmgPrev = -1;
        public List<KeyValuePair<string, KitEffect>> Pending = new List<KeyValuePair<string, KitEffect>>();
        public bool Visible { get { var m = E.Movement; return m == null || (m.LastSnapshotHadPosition && m.IsInLineOfSight); } }
    }
    sealed class Ctx : IKitContext, IKitWorld
    {
        public bool TryCharacter(EntityId id, out KitCharacterInfo info)
        {
            Char c; info = default(KitCharacterInfo); if (!Chars.TryGetValue(id, out c) || double.IsNaN(c.Health)) return false;
            info = new KitCharacterInfo { Id = id, TypeId = c.E.TypeId, Team = c.Team, Health = (float)c.Health, MaxHealth = (float)F(c.E, "MaxHealth", 0), MaxRecoveryHealth = (float)c.MaxRecovery, Energy = (float)F(c.E, "Energy", 0), IsDead = c.Dead };
            return true;
        }
        public IEnumerable<KitObject> Objects(EntityId owner, EntityId target, int typeId) { return Enumerable.Empty<KitObject>(); }
        public bool TryObject(EntityId id, out KitObject obj) { obj = null; return false; }
        /// <summary>Host rule (gate): the target holds a live DirectHitCounter buff (Parry, TimeBenderBuff, KunjuBuff, ...) of the other team.</summary>
        public bool IsCountering(EntityId target, EntityId attacker, int sourceType)
        {
            foreach (var b in BuffsOn(target)) { RetailType bt; if (Cat.TryGet(b.TypeId, out bt) && bt.Is("DirectHitCounter")) return true; }
            return false;
        }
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
        public int PierceSeen; public HashSet<EntityId> MeleeSeen; public List<EntityId> ImpaleHits;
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
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Shifu kit gate.json");

        var schema = NetworkSchema.LoadClient(dataDir, new NetworkSchemaOptions { GameplayVersion = 409 });
        Out.WriteLine("v409 schema " + schema.NumTypes + " types from " + dataDir);
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        ShifuKit.Install(cat);
        ShifuKit.ApplyOwnModifiers = true;   // the gate runs scripts without the host, so the kit applies its own damage/heal multipliers
        var D = ShifuKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(ShifuData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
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
            var chars = new Dictionary<EntityId, Char>(); var shifu = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var anyOwner = new Dictionary<EntityId, EntityId>(); // any object -> its champion (Kunju attackers)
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
                        if (e.TypeName == Champion) shifu.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (shifu.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null) continue;   // every champion (enemy rites: Dehydration)
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                // releases: AbilityCastCount steps on Shifu (spec R2), attributed to CastingAbilityType
                foreach (var b in shifu)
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

                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner"); if (o == null) continue;
                    EntityId ch; anyOwner[Id(e)] = chars.ContainsKey(o.Value) ? o.Value : anyOwner.TryGetValue(o.Value, out ch) ? ch : o.Value;
                }
                foreach (var b in shifu) { Char bc; if (chars.TryGetValue(b, out bc) && bc.Aim.HasValue && V2.Len(bc.Aim.Value) > 0.1f) ctx.Aim[b] = V2.Norm(bc.Aim.Value); }
                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    if (o == null) continue;
                    EntityId champ;
                    if (shifu.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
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
                // melee hit lists (recorded TargetsHit = the Strikes component's host event)
                foreach (var l in live.Values.ToList())
                {
                    if (l.O == null || !MeleeDef.IsMelee(l.O.Type) || !(t.Spawned.Contains(l.E) || t.Updated.Contains(l.E))) continue;
                    if (l.MeleeSeen == null) l.MeleeSeen = new HashSet<EntityId>();
                    foreach (var tid in Hits(l.E))
                    {
                        if (!l.MeleeSeen.Add(tid)) continue;
                        var view = ctx.Views.FirstOrDefault(v => v.Id == tid);
                        if (view.Id != tid) { Char hc; if (!chars.TryGetValue(tid, out hc)) continue; view = new CharacterView { Id = tid, TypeId = hc.E.TypeId, Team = hc.Team, Position = new Vector2(1e4f, 1e4f), SpellCollisionRadius = hc.Radius }; }
                        if (!t.Spawned.Contains(l.E)) Measure(l.Type + " melee hit after spawn (ticks)", (t.Ms - l.O.SpawnMillis) / 34.0);
                        ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
                    }
                }
                // Impale contacts: the recorded ImpactEffect event (EffectEventSpell, Effect = Impale.ImpactEffect, Target = hit character)
                foreach (var e in t.Spawned)
                {
                    if (e.TypeName != "EffectEventSpell") continue;
                    var eff = Str(e, "Effect"); var tg = Ref(e, "Target"); EntityId champ;
                    if (eff == null || tg == null || !owned.TryGetValue(Id(e), out champ)) continue;
                    var dash = live.Values.FirstOrDefault(x => x.O != null && x.S is ImpaleScript && x.O.Owner == champ && eff.Contains(x.O.Type.String("ImpactEffect", "#none")));
                    if (dash == null) continue;
                    var view = ctx.Views.FirstOrDefault(v => v.Id == tg.Value);
                    if (view.Id != tg.Value) continue;
                    if (dash.ImpaleHits == null) dash.ImpaleHits = new List<EntityId>();
                    dash.ImpaleHits.Add(tg.Value);
                    Measure("Impale contact tick - spawn (ticks)", (t.Ms - dash.O.SpawnMillis) / 34.0);
                    ctx.Effects.Add(Marker(dash)); dash.S.OnHit(ctx, dash.O, view, view.Position);
                }
                KunjuTriggers(ctx, t, live, removedBy, anyOwner, chars, shifu, spawnedOwned);
                ctx.PostMove = true;
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    if (l.O != null && l.S is ImpaleScript) ImpaleGeometry(l, ctx, chars);
                    if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, Reason(kv.Value.Record)); }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, shifu, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
            Out.WriteLine(rn + ": Spearmaster " + string.Join(",", shifu) + " ticks " + ticks + " releases " + releases + " scripted objects " + objects + (map == null ? " (no map)" : ""));
            if (shifu.Count > 0) GateEvidence.Used(file, GateEvidence.Version);
            if (shifu.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "folder", Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))) + "\\" + Path.GetFileName(Path.GetDirectoryName(file)) }, { "gameplayVersion", hdr.GameplayVersion }, { "matchType", hdr.MatchType }, { "spearmaster", shifu.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "releases", releases }, { "scriptedObjects", objects },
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
        if (rem.Fields.Any(f => f.Hash == WallHitPayload)) return KitRemoveReason.Wall;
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
        if (p[0] == "ImpaleBack") { ImpaleBack = float.Parse(p[1], Inv); return; }
        if (p[0] == "ImpaleLateralBody") { ImpaleLateralBody = p.Length < 2 || p[1] == "1"; return; }
        if (p[0] == "SeedKunjuFromFly") { SeedKunjuFromFly = p.Length < 2 || p[1] == "1"; return; }
        if (p[0] == "DurationWireFloor") { DurationWireFloor = p.Length < 2 || p[1] == "1"; return; }
        if (p[0] == "SyncRage") { SyncRage = p.Length < 2 || p[1] == "1"; return; }
        var f = typeof(ShifuKit.Measured).GetField(p[0]); if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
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
            var ad = Vec(e, "AimDirection"); if (ad.HasValue) c.Aim = ad;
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

    // ------------------------------------------------------------ Impale contact model (measured beside the recorded contacts)
    /// <summary>Contact model for the host: on the dash's removal tick (post-move owner pose P1, dash direction d from the spawn pose to
    /// TargetPosition) an enemy is hit when its centre lies within along in [-ImpaleBack, Length] and |lateral| &lt;= Radius + its radius.</summary>
    static float ImpaleBack = 0.5f; static bool ImpaleLateralBody = true;
    static void ImpaleGeometry(Live l, Ctx ctx, Dictionary<EntityId, Char> chars)
    {
        Char oc; if (!chars.TryGetValue(l.O.Owner, out oc)) return;
        var p1 = CurrentPos(oc); var sc = (ImpaleScript)l.S; var d = sc.DashDirection(ctx, l.O);
        float len = l.O.Type.Single("Length"), rad = l.O.Type.Single("Radius");
        var hits = l.ImpaleHits ?? new List<EntityId>();
        foreach (var c in chars.Values)
        {
            if (c.Team == oc.Team || c.Dead || !c.HasPos || c.UnHitable || !c.Visible) continue;
            var v = CurrentPos(c) - p1; float along = v.X * d.X + v.Y * d.Y, lat = Math.Abs(v.X * d.Y - v.Y * d.X);
            if (along < -3 || along > len + 3 || lat > 4) continue;
            bool hit = hits.Contains(c.Id);
            Measure("Impale " + (hit ? "hit" : "miss") + " along (m)", along); Measure("Impale " + (hit ? "hit" : "miss") + " lateral - body (m)", lat - c.Radius);
            bool pred = along >= -ImpaleBack && along <= len + (ImpaleLateralBody ? c.Radius : 0) && lat <= rad + (ImpaleLateralBody ? c.Radius : 0);
            Check("Impale", "contactModel(diag)", pred == hit, "t? pred " + pred + " rec " + hit + " along " + along.ToString("0.00") + " lat " + lat.ToString("0.00") + " r " + c.Radius);
        }
    }

    // ------------------------------------------------------------ Kunju triggers (host event OnNegated)
    /// <summary>Enemy melee entities -> characters already in their TargetsHit (only newly added targets are hits this tick).</summary>
    static readonly Dictionary<EntityState, HashSet<EntityId>> EnemyMeleeSeen = new Dictionary<EntityState, HashSet<EntityId>>();
    /// <summary>Gate seeding: when no enemy-side evidence is visible (pulse buffs such as RetributionChannel, out-of-sight attackers) the attacker
    /// is seeded from the recorded KunjuFly EnemyTarget, as melee hit lists are seeded from TargetsHit. Off = evidence only.</summary>
    static bool SeedKunjuFromFly = true;
    static void KunjuTriggers(Ctx ctx, ReplayTick t, Dictionary<EntityState, Live> live, Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> anyOwner,
        Dictionary<EntityId, Char> chars, HashSet<EntityId> shifu, List<EntityState> spawnedOwned)
    {
        var newMelee = new List<KeyValuePair<EntityState, EntityId>>();
        foreach (var e in t.Spawned.Concat(t.Updated))
        {
            var rt = ctx.Cat.Get(e.TypeId); if (rt == null || !MeleeDef.IsMelee(rt)) continue;
            HashSet<EntityId> seen; if (!EnemyMeleeSeen.TryGetValue(e, out seen)) EnemyMeleeSeen[e] = seen = new HashSet<EntityId>();
            foreach (var h in Hits(e)) if (seen.Add(h)) newMelee.Add(new KeyValuePair<EntityState, EntityId>(e, h));
        }
        foreach (var r in t.Removed) if (r.Final != null) EnemyMeleeSeen.Remove(r.Final);
        foreach (var l in live.Values.ToList())
        {
            if (l.O == null || !(l.S is KunjuBuffScript) || l.O.Get("fired", false)) continue;
            var prot = l.O.Target.IsNone ? l.O.Owner : l.O.Target;
            var attackers = new List<KeyValuePair<EntityId, string>>();
            foreach (var kv in removedBy)
            {
                var e = kv.Key; var rt = ctx.Cat.Get(e.TypeId); if (rt == null) continue;
                EntityId a; if (!anyOwner.TryGetValue(Id(e), out a) || shifu.Contains(a) || !chars.ContainsKey(a)) continue;
                bool names = kv.Value.Record.Fields.Any(f => { var id = ParseId(f.Value.ToString()); return id.HasValue && (id.Value == l.O.Id || id.Value == prot); });
                if (names) attackers.Add(new KeyValuePair<EntityId, string>(a, "removal:" + e.TypeName));
            }
            foreach (var kv in newMelee)
            {
                EntityId a; if (kv.Value != prot || !anyOwner.TryGetValue(Id(kv.Key), out a) || shifu.Contains(a)) continue;
                attackers.Add(new KeyValuePair<EntityId, string>(a, "melee:" + kv.Key.TypeName));
            }
            var fly = spawnedOwned.FirstOrDefault(e => e.TypeName == "KunjuFly" && (Ref(e, "Target") ?? default(EntityId)) == prot);
            bool recorded = fly != null;
            if (recorded || attackers.Count > 0)
                Check("KunjuBuff", "trigger evidence(diag)", recorded == (attackers.Count > 0), "t" + t.Number + " recorded KunjuFly " + recorded + " evidence " + string.Join(",", attackers.Select(x => x.Value + "<-" + x.Key)));
            if (attackers.Count == 0 && recorded && SeedKunjuFromFly) { var et = Ref(fly, "EnemyTarget"); if (et.HasValue) attackers.Add(new KeyValuePair<EntityId, string>(et.Value, "seeded:KunjuFly")); }
            if (attackers.Count == 0) continue;
            var first = attackers.First();
            Inc(TriggerKinds, first.Value.Substring(0, first.Value.IndexOf(':')));
            if (recorded) { var et = Ref(fly, "EnemyTarget"); Check("KunjuBuff", "attacker = KunjuFly EnemyTarget", et.HasValue && et.Value == first.Key, "t" + t.Number + " evidence " + first.Value + "<-" + first.Key + " recorded " + et); }
            Char ac; var view = chars.TryGetValue(first.Key, out ac) ? new CharacterView { Id = ac.Id, TypeId = ac.E.TypeId, Team = ac.Team, Position = ac.Pos, SpellCollisionRadius = ac.Radius } : new CharacterView { Id = first.Key };
            ctx.Effects.Add(Marker(l)); l.S.OnNegated(ctx, l.O, view, new KitHitInfo { Source = first.Key });
        }
    }
    static readonly SortedDictionary<string, int> TriggerKinds = new SortedDictionary<string, int>(StringComparer.Ordinal);

    // ------------------------------------------------------------ comparison
    static bool SyncRage = true;
    /// <summary>Measured: the synced Duration of a distance-scaled TravelBuff (JavelinBuff) is the computed value truncated to 0.01 s (recorded 0.28 for 0.2889; residual always in (-0.01, 0]).</summary>
    static bool DurationWireFloor = true;
    static readonly HashSet<string> NotPredicted = new HashSet<string>(StringComparer.Ordinal) { "Impale", "SpearLungeImpale", "Fleetfoot", "TempestRushBuff", "KunjuBuff", "WhirlwindBuff",
        "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell", "VoiceOverEffectEvent" };
    static readonly HashSet<string> SpawnRecall = new HashSet<string>(StringComparer.Ordinal) { };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> shifu, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, ShifuData D, Dictionary<EntityState, Live> live)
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

        foreach (var a in shifu)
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
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " " + a + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + "->" + kv.Value.Target + "(" + CharType(chars, kv.Value.Target) + "):" + kv.Value.Amount.ToString("0.###") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : "") + BuffNames(kv.Value.Target) + DistTo(chars, a, kv.Value.Target))) + "]");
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
            double rg = F(c.E, "Rage", double.NaN);
            if (!double.IsNaN(rg) && !double.IsNaN(c.Rage))
            {
                double drg = rg - c.Rage, prg = mine.Where(kv => kv.Value.Kind == KitEffectKind.ChargeProgress && kv.Value.Note == "Rage").Sum(kv => kv.Value.Amount);
                if (Math.Abs(drg) > 0.01 || Math.Abs(prg) > 0.01)
                {
                    var rc = mine.Where(kv => kv.Value.Kind == KitEffectKind.ChargeProgress).Select(kv => kv.Key).Distinct().ToList();
                    string rk = rc.Count == 0 ? "(none predicted)" : rc.Count == 1 ? rc[0] : "(mixed)";
                    Check(rk, "rage", Math.Abs(drg - prg) < 0.01, "t" + t.Number + " " + a + " dRage " + drg + " predicted " + prg + " (mirror " + D.RageOf(a) + ")");
                }
            }
            if (!double.IsNaN(rg)) { c.Rage = rg; if (SyncRage) D.Rage[a] = (int)rg; }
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
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006 || (DurationWireFloor && Math.Abs(F(m, "Duration", -1) - Math.Floor(ef.Duration * 100 + 1e-4) / 100) < 1e-4), "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Duration > 0) Measure(kv.Key + " " + bname + " Duration recorded - predicted (s)", F(m, "Duration", -1) - ef.Duration);
            if (ef.Payload != null && ef.Payload["EnemyTarget"] is EntityId) Check(kv.Key, "enemyTarget:" + bname, Ref(m, "EnemyTarget") == (EntityId)ef.Payload["EnemyTarget"], "t" + t.Number + " recorded " + Ref(m, "EnemyTarget") + " predicted " + ef.Payload["EnemyTarget"]);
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
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00") + " |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || NotPredicted.Contains(e.TypeName) || e.TypeName.StartsWith("ArenaEquipment", StringComparison.Ordinal)) continue;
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
    static bool DiagFon = Environment.GetEnvironmentVariable("BLOSSOM_DIAG_FON") == "1";
    static Dictionary<EntityId, List<KitBuffView>> DiagBuffs; static RetailCatalog DiagCat;
    static string BuffNames(EntityId id) { List<KitBuffView> l; if (DiagBuffs == null || !DiagBuffs.TryGetValue(id, out l) || l.Count == 0) return ""; return "{" + string.Join(",", l.Select(b => Name(DiagCat, b.TypeId))) + "}"; }
    static string DistTo(Dictionary<EntityId, Char> chars, EntityId a, EntityId b) { Char x, y; return chars.TryGetValue(a, out x) && chars.TryGetValue(b, out y) ? " d=" + V2.Dist(CurrentPos(x), CurrentPos(y)).ToString("0.00") + (y.Visible ? "" : " hidden") : ""; }
    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefixes (';')
        new[]{"SpearSlash","Strikes","script","melee hit list (Strikes); Damage 10 + EnergyGain 5 (characters); first hit +Rage 1; no knockback (inherited KnockbackRange 0.7 unused)","SpearSlash"},
        new[]{"SpearSlashSecond","Strikes","script","same script (combo second swing, same constants)","SpearSlashSecond"},
        new[]{"ChargedKunjuSpearSlash","Strikes","script","readiness slash: Damage 17 (+PoisedToStrike 8) + EnergyGain 5, +Rage; consumes KunjuMeleeAttackBuff","ChargedKunjuSpearSlash"},
        new[]{"Impale","Movement","script","Dash; spends all Rage; contact on the last tick: Damage 10 + BonusDamage 5 x Rage (+Thrust 3), reduced per further target; EnergyGain 6; FullyCharged knockback 1/0.3; CeremonialSpear heal 2 + 2 x Rage; Skewer slow","Impale"},
        new[]{"SpearLungeImpale","Movement","script","SpearLunge variant (Range 3, Duration 0.3); same script","SpearLungeImpale"},
        new[]{"Javelin","Projectile","script","flight = Projectile; hit Damage 12 (+JavelinMaster 4) + EnergyGain 8; owner JavelinBuff leap (Duration lerp(0.2, 0.4, D/14)); DirtyTricks Immobilize 1.2","Javelin;recall:JavelinBuff;recall:Immobilize"},
        new[]{"SpearSlingerRecastJavelin","Projectile","script","SpearSlinger recast; same script","SpearSlingerRecastJavelin"},
        new[]{"KunjuBuff","Effects","script","Trance counter; host OnNegated: heal Healing 16 (+Mantra 10), KunjuFly leap at the attacker, RemoveSelf","KunjuBuff;recall:KunjuFly"},
        new[]{"KunjuFly","Movement","script","TravelBuff at the attacker; landing: KunjuFleetfoot 0.5 s + KunjuMeleeAttackBuff 3 s, +Rage","KunjuFly;recall:KunjuFleetfoot;recall:KunjuMeleeAttackBuff"},
        new[]{"Fleetfoot","Effects","script","haste buff; ReadiedOffense readiness at the end; SwiftFeet follow-up haste; Meditation ally heal","Fleetfoot;recall:SwiftFeetBuff"},
        new[]{"TempestRushBuff","Effects","script","EX haste buff; same script","TempestRushBuff"},
        new[]{"TendonSwing","Strikes","script","AreaMelee hit list; Damage 12 (+WhirlingBlade 4) + Incapacitate 2.3 s; WhirlingBlade energy 15; ReadiedBlade readiness","TendonSwing;recall:Incapacitate"},
        new[]{"WhirlwindBuff","Effects","script","ultimate channel; WhirlwindShield 30 on spawn; Ticks: Damage 112 / 12 within Radius 2","WhirlwindBuff;recall:WhirlwindShield"},
        new[]{"Harpoon","Projectile","script","EX Javelin: Damage 16 + pull (no v409 cast)","Harpoon"},
    };
    static readonly string[][] RiteTable = {
        new[]{"ThrustUpgrade","script","ImpaleScript +BonusDamage (+BonusDamagePerCharge x Rage)"},
        new[]{"SpearLungeUpgrade","generic","Impale -> SpearLungeImpale ability swap (Rites engine; v410 43/43 SpearLungeImpale checks)"},
        new[]{"CeremonialSpearUpgrade","script","ImpaleScript: heal CeremonialSpearHealingBonus + PerCharge x Rage on a hit"},
        new[]{"TheSpearIsTheWayUpgrade","exception","BonusEnergy 8 with Fleetfoot/TempestRush (trigger not scripted)"},
        new[]{"MeditationUpgrade","script","FleetfootScript: Healing 14 to allies within Radius 4 on the cast, not Shifu (v410 corrected: 8/8 casts, no self heal)"},
        new[]{"SkewerUpgrade","script","ImpaleScript: BuffType slow SlowDurationBase + SlowDurationBonus x Rage"},
        new[]{"PoisedToStrikeUpgrade","script","SpearSlashScript: charged slash +PoisedToStrikeBonusDamage"},
        new[]{"MantraUpgrade","script","KunjuBuffScript: +MantraHealing on the trigger"},
        new[]{"SpearSlingerUpgrade","generic","Javelin RecastAbility (cast pipeline) -> SpearSlingerRecastJavelin (scripted)"},
        new[]{"JavelinMasterUpgrade","script","JavelinScript +BonusDamage (range factor: Projectile Range from the synced spawn)"},
        new[]{"DirtyTricksUpgrade","script","JavelinScript: DirtyTricksBuffType (Immobilize) DirtyTricksRootDuration"},
        new[]{"WhirlingBladeUpgrade","script","TendonSwingScript +BonusDamage, EnergyGain"},
        new[]{"SpearDanceUpgrade","generic","WhirlwindBuff speed modifier (Effects fold)"},
        new[]{"FerociousStanceUpgrade","script","Rage max +RageBonus; KunjuFly landing +ChargeAmount Rage"},
        new[]{"ReadiedOffenseUpgrade","script","FleetfootScript: ReadinessBuff (KunjuMeleeAttackBuff) when Fleetfoot ends"},
        new[]{"ReadiedBladeUpgrade","script","TendonSwingScript: readiness buff on a hit"},
        new[]{"SwiftFeetUpgrade","script","FleetfootScript: SwiftFeetBuff BonusDuration at the end"},
    };
    static readonly string[][] OtherObjects = {
        new[]{"Spearmaster","champion","Shifu (ledger 763360732)"},
        new[]{"SpearSlashAbility, SpearSlashSecondAbility, ChargedKunjuSpearSlashAbility, ImpaleAbility, SpearLungeImpaleAbility, JavelinAbility, SpearSlingerJavelinAbility, HarpoonAbility, FleetfootAbility, TempestRushAbility, KunjuAbility, TendonSwingAbility, WhirlwindAbility","Cast","ability rows: release timing / energy / cooldown / charges by the Cast library; not kit scripts"},
        new[]{"JavelinBuff, KunjuFly","Movement","TravelBuff motion (Displacement Travel); created by the Javelin / Kunju scripts"},
        new[]{"KunjuFleetfoot, KunjuMeleeAttackBuff, SwiftFeetBuff, WhirlwindShield","Effects","plain buffs (haste / readiness / shield) created by scripts"},
        new[]{"Rage","(champion)","Rage component: hosts own the synced field; scripts emit ChargeProgress Note Rage"},
    };
    static readonly List<string> Findings = new List<string> {
        "Shifu's retail folder is Characters\\Spearmaster (champion type Spearmaster 763360732 = ledger id). No v410 recording has one; 4 installed v409 recordings do (240325-061509, 240403-052448, 250714-051224, 251029-042822; 14 Spearmaster entities, 1,359 releases). They decode with dataserver/data/v409 (a private copy can be passed with --data); constants come from the v410 RetailCatalog. Every recorded Shifu runs the same 5 rites (CeremonialSpear, FerociousStance, DirtyTricks, ReadiedOffense, Thrust): the other 12 rites are data-only, unscored.",
        "Spear Slash (SpearSlash / SpearSlashSecond / ChargedKunjuSpearSlash): per enemy in the recorded TargetsHit Damage 10 (charged 17) + EnergyGain 5; the swing adds Rage 1 (Rage constant, inherited by the charged slash). The inherited KnockbackRange 0.7 / KnockbackType is never used (0 Knockback spawns from 434 swings; SlashKnockback=1: 90.08%). Hits listed on a target holding a DirectHitCounter buff (Parry, TimeBenderBuff) deal nothing and give no energy or Rage (RespectCounters=0: 95.91%).",
        "Rage (MaxRage 3 + FerociousStance RageBonus 1 = 4): +1 per slash that hits, +ChargeAmount 1 on the KunjuFly landing (FerociousStance), spent entirely by Impale on its LAST tick (the removal tick, not the spawn tick: rage 148/148 after the fix, 0/148 before). Impale's synced spawn flag FullyCharged = Rage at max. With the host's Rage synced into the mirror every tick rage checks pass; mirror-only (SyncRage=0) 95.88% because Rage also resets at round start outside the kit's view.",
        "Impale: contacts happen on the dash's removal tick (recorded ImpactEffect EffectEventSpell per hit target: 176 contacts, median 2 ticks after spawn). Damage per target k (0-based) = (Damage 10 + BonusDamage 5 x Rage + Thrust 3) x (1 - DamageReductionPerHit 0.4)^k (Rage 3, 2 targets: 28 + 16.8 = 44.8; ImpaleReductionPerHit=0: 96.95%); EnergyGain 6 per target (ImpaleEnergyOnce=1: 97.27%); knockback KnockbackRange 1 / KnockbackDuration 0.3 along the dash only when FullyCharged (24/24, TargetPosition 0.025 m median with input influence; on every hit: 93.70%); CeremonialSpear heals (2 + 2 x Rage) per target with the same reduction (8 + 4.8 = 12.8; once per dash 97.24%, unreduced 97.24%). Rage is spent even when the dash misses.",
        "Impale contact model (host side, measured beside the recorded contacts): post-move owner pose on the removal tick, dash direction spawn pose -> TargetPosition; an enemy is hit when along is in [-0.5, Length 2.6 + its radius] and |lateral| <= Radius 0.8 + its radius: 261/297 agreements (87.9%; hit lateral - body median -0.25 m, p90 0.26 m; ImpaleBack 0 / 1.0: 259 / 260, no body in the lateral test: 232). Not good enough to replace the host's contact event; open.",
        "Javelin: projectile hit (recorded removal Target) Damage 12 + EnergyGain 8, DirtyTricks Immobilize 1.2 s (103/103 durations), and the owner leaps (JavelinBuff TravelBuff, UseDistanceFraction: Duration = lerp(MinDuration 0.2, Duration 0.4, D / MaxRange 14)) with D = |owner - target| - 1.3 m (JavelinStop 1.0: 96.80%, 1.2: 97.39%, 1.3: 97.63%, 1.4: 97.60%, 1.5: 97.57%). A Javelin that hits a wall (removal payload -6723727 with contact point + normal) also leaps the owner to the contact point, 0.8 m short (13 spawns unexplained without it; JavelinWallLeap=0: 97.10%; wall stop 0.5 / 1.1: 97.30 / 97.42%). The synced JavelinBuff Duration is the computed value truncated to 0.01 s (recorded 0.28 for 0.2889; residual always in (-0.01, 0]; DurationWireFloor=0: 96.33%).",
        "Kunju (KunjuBuff: Trance + DirectHitCounter): a negated direct hit heals the holder Healing 16 (31/31), applies KunjuFly (TravelBuff 0.15 s, EnemyTarget = the attacker, 35/35) and ends the counter; the KunjuFly landing (removal) applies BuffType KunjuFleetfoot 0.5 s + BuffType2 KunjuMeleeAttackBuff 3 s (readiness for ChargedKunjuSpearSlash) and +1 Rage (37/37). Removal payload -436697301 means 'channel ended early' (also a stun interrupt without a trigger, 240325 t7315), so the trigger truth is the KunjuFly spawn. Enemy-side evidence (a projectile removal naming Shifu or the counter, a new enemy melee TargetsHit entry for Shifu) finds 26/35 triggers; the rest are pulse/channel hits (RetributionChannel) - the gate seeds those from the recorded KunjuFly EnemyTarget (SeedKunjuFromFly=0: 97.09%).",
        "ReadiedOffense: the readiness buff (KunjuMeleeAttackBuff, no AbilityType) is applied when Fleetfoot ends only if a SpearSlash-family swing hit during Fleetfoot (23/23; any hit by Shifu: 46%, unconditional: 19%; applied on the cast: kit table 93.27%).",
        "Healing folds (other champions' buffs): an allied Blossom's Empower (HealthfulBarkBuff, EmpowerFactor 0.3) raises Shifu's heals (CeremonialSpear 2 -> 2.6) but NOT his damage (Impale 13 and Javelin 12 unchanged; EmpowerDamage=1: 96.92%); receiver reductions add up with it: SandsOfTimeBuff + Dehydration 0.25 (6 -> 4.5), ToxicBoltDebuff + WeakeningToxic 0.2 (Kunju 16 -> 12.8). EmpowerFold=0: 96.74%. Support stat = effective self heal.",
        "Whirlwind (WhirlwindBuff, Ticks): WhirlwindShield ShieldAmount 30 for the buff Duration on spawn (20/20); TickCount 12 ticks of Damage 112 / 12 = 9.33 to enemies within Radius 2 (+ their radius) at k x Duration / (TickCount - 1) = k x 0.25 s, first tick on the first frame after the spawn, one server frame (<= 34 ms) of look-ahead (recorder gaps make FrameMillis longer and fired ticks early; (k+1) x D / n timing: 94.75%). Energy drains each tick (EnergyCost 75 + InitialEnergyCost 25: Cast/Effects). While WhirlwindShield absorbs damage Shifu's Support rises by the absorbed amount (shield-absorb Support credit, Vitals).",
        "Tendon Swing (EX): AreaMelee hit list; Damage 12 + Incapacitate (BuffType) for StunDuration 2.3 s (5/5).",
        "Release coverage: 1,359 attributed releases (SpearSlash 327, SpearSlashSecond 248, Impale 303, Javelin 206, Fleetfoot 123, Kunju 59, ChargedKunjuSpearSlash 52, Whirlwind 22, TendonSwing 7, TempestRush 3, Galopp/Mount 9); every cast object (1,202) is driven by a kit script. Harpoon (EX Javelin), SpearLungeImpale, SpearSlingerRecastJavelin and TempestRush effects have no or almost no v409 evidence.",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "KitApi (additive): KitCharacterInfo.Rage (and MaxRage) so Rage scripts (Shifu Impale BonusDamage x Rage, CeremonialSpear) read the host's synced Rage instead of a script mirror; today ShifuData.Rage mirrors it from ChargeProgress effects and the gate resyncs it from the recording.",
        "Host contract: piercing melee dashes (Dash with IsMeleeAttack + IsPiercing, Length/Radius: Impale) need a host contact event on the dash's last tick listing every target in hit order (OnHit per target, k-th call = k-th target); the gate seeds it from the recorded ImpactEffect EffectEventSpell; a geometric model agrees 87.9%.",
        "Host contract: OnNegated for Trance/DirectHitCounter buffs must also fire for pulse and channel hits (RetributionChannel) and out-of-sight attackers; IsCountering must cover DirectionalShield counters (TimeBenderBuff) for melee hit lists (slash TargetsHit lists include counter holders whose hit deals nothing).",
        "Effects/Vitals: one shared healing fold - an ally's Empower (HealthfulBarkBuff) raises heals but not damage for champions other than Blossom; receiver reductions (SandsOfTimeBuff+Dehydration, ToxicBoltDebuff+WeakeningToxic) are additive. Blossom and Shifu each carry a copy.",
        "Vitals: a shield owner's Support stat rises by the damage its shield absorbs (WhirlwindShield: Support +6 / Shield -6 per enemy hit); today '(none predicted) heal(support)' rows.",
        "Movement/TravelBuff: the synced Duration of distance-scaled TravelBuffs is truncated to 0.01 s on the wire (JavelinBuff); JavelinBuff stops short of the target (~1.3 m centre to landing, wall ~0.8 m) - a TravelBuff stop-distance rule in DisplacementRules would replace the kit constants.",
        "KitTicks.Due: look-ahead must be one server frame (<= 34 ms), not the recorder's FrameMillis (recording gaps fired Whirlwind ticks early); WhirlwindScript passes Math.Min(FrameMillis, 34).",
        "Gate tooling: a shared v409 loader with a private data copy - concurrent gates lock dataserver/data/v409/Gameplay.go.bin (IOException); ShifuGate takes --data <dir>.",
    };

    /// <summary>Kit-table rate with each measured switch flipped (defaults: 97.63%; ShifuGate --variant name=value).</summary>
    static readonly Dictionary<string, object> SwitchAlternatives = new Dictionary<string, object> {
        { "SlashKnockback=1", 90.08 }, { "RageOncePerSwing=0", "97.63 (no multi-target swing with Rage room: undecided)" }, { "ImpaleReductionPerHit=0", 96.95 }, { "ImpaleEnergyOnce=1", 97.27 },
        { "ImpaleKnockbackFullOnly=0", 93.70 }, { "CeremonialOncePerDash=1", 97.24 }, { "CeremonialReducedPerHit=0", 97.24 }, { "RespectCounters=0", 95.91 }, { "EmpowerFold=0", 96.74 },
        { "EmpowerDamage=1", 96.92 }, { "ReadinessOnFleetfootEnd=0", 93.27 }, { "ReadinessNeedsHit=0", 91.53 }, { "ReadinessNeedsHit=2", 93.41 }, { "JavelinWallLeap=0", 97.10 },
        { "JavelinStop=1.0 / 1.2 / 1.4 / 1.5 / 1.6", "96.80 / 97.39 / 97.60 / 97.57 / 97.51" }, { "JavelinWallStop=0.5 / 1.1", "97.30 / 97.42" }, { "WhirlwindTickOnImpact=0", 94.75 },
        { "KunjuFlyRageAlways", "untestable (FerociousStance on every recorded Shifu)" }, { "KunjuMantraAdds", "untestable (no Mantra)" },
        { "gate DurationWireFloor=0", 96.33 }, { "gate SeedKunjuFromFly=0", 97.09 }, { "gate SyncRage=0", 95.88 },
        { "gate ImpaleBack=0 / 1.0, ImpaleLateralBody=0 (contactModel diag)", "259 / 260, 232 of 297 (default 261)" } };
    static readonly List<string> Remains = new List<string> {
        "Impale contact geometry: the kit relies on the host's contact event; the measured capsule model agrees 87.9% (36 disagreements).",
        "Kunju triggers from pulse/channel hits (9/35) have no enemy-side evidence in the gate (seeded from KunjuFly EnemyTarget); 2 KunjuFly spawns are unexplained (trigger not seen).",
        "Javelin flights: Projectile component 109/119 hits (target choice / range end on crowded shots) - Projectile library.",
        "Whirlwind: 4/102 tick damage misses (targets in range that took no damage: Retribution/immune states, RiteOfEarth objects, a 3-target tick during a round transition).",
        "Rites with no v409 evidence: Mantra, PoisedToStrike, Skewer, Meditation, SwiftFeet, TheSpearIsTheWay (trigger not scripted), SpearSlinger, JavelinMaster, WhirlingBlade, ReadiedBlade, SpearDance, SpearLunge; Harpoon (0 casts) and TempestRush (3 casts) effects unscored.",
        "Shield-absorb Support credit (WhirlwindShield) and Rage resets at round start are host/Vitals rules ('(none predicted)' rows).",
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
        var scripts = ShifuKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(ShifuKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Shifu kit scripts (dataserver/Kits/Shifu; retail folder Characters\\Spearmaster) replay-seeded against every installed v409 recording with a Spearmaster (no v410 recording has one; v409 gameplay = v410, only SharedSeason* types differ). Replays decoded with dataserver/data/v409 (NetworkStructure.bin + Gameplay.go.bin); constants from the v410 retail catalog. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; melee hits use the recorded TargetsHit lists; Impale contacts the recorded ImpactEffect events; Kunju triggers enemy-side evidence (negated projectile / melee hit list)." },
            { "summary", new Dictionary<string, object> { { "byVersion", GateEvidence.Summary() }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "releases", Releases }, { "castObjectSpawns", CastObjectSpawns },
            { "replays", replays }, { "measuredSwitches", measured }, { "measuredSwitchAlternatives(kitTableRate)", SwitchAlternatives }, { "whatRemains", Remains }, { "kunjuTriggerEvidence", TriggerKinds }, { "kitTable", table },
            { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] } }).ToList() },
            { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "note", r[2] } }).ToList() },
            { "checks", T.Json() }, { "distributions", dist }, { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes (they count in allAttributed, not in the kit table). recall:* rows count recorded Shifu-owned spawns explained by a prediction on the same tick." } };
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
