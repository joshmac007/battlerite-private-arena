// CroakGate.exe [gameRoot] [out.json|-] [--replays a,b] [--replays-dir <dir>[,<dir>]] [--variant name=value ...] [--data <v409 dir>]
// 2026-11-30: reads every v409 AND v410 recording with the champion (v410 with the retail schema NetworkSchema.Default) plus any
// --replays-dir folder (e.g. a friend's recordings of the same matches: a recording of a match already counted replaces it only when its
// client played this champion, otherwise it is dropped; Kits/Tools/GateEvidence.cs). Report summary.byVersion = v409 / v410 / combined.
// Statements below that say "no v410 recording" predate this; the v410 evidence notes are in the report findings and dataserver/README.md.
// Replay-seeded gate for the Croak kit scripts (Kits/Croak/CroakKit.cs; retail folder Characters\Ranid) on the five v409 recordings with
// a Ranid (240402-051833, 240724-044201, 240725-043318, 250728-062729, 251029-045443; ~2,200 releases). Croak has no v410 recording; v409
// gameplay is identical to v410 (only 100 SharedSeason* types differ: Data host - v409 round trip.json), so the replays are decoded with
// the v409 schema (dataserver/data/v409: NetworkStructure.bin + Gameplay.go.bin) and the constants come from the v410 catalog.
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Croak-owned object a script drives
// (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like MatchSim would, and compares the
// emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Croak vs his Damage stat rise
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted Heal on a target vs the target's Health rise this tick (rise >= predicted - 0.11 and no more than predicted + regen)
//   buffs    : predicted ApplyBuff (target, type) vs recorded Croak-owned buff spawns on that target this tick (+ Duration)
//   consume  : predicted RemoveBuff vs recorded removal of that buff type on the target this tick
//   recall   : recorded Croak-owned buff spawns explained by a prediction on the same tick
//   landing  : Throw component (replay seed) landing tick vs the recorded ToxinMuck removal
// Hit inputs (the host's component events): melee hits = the recorded TargetsHit list; Toxin Muck = Throw.Tick affected list on the landing
// tick; Noxious Lunge / Frog Slice contacts = the recorded hit effect (EffectEventSpell pair on the target), scored separately against the
// host contact finder (DashSweep rule, +-1 tick); Venom Wind contacts = the finder; Frog Leap landing = the script's own cone (scored against
// the recorded hit effects). Direct hits on a countering target (DivineShieldBuff facing, Parry, ...) are negated by the host (no OnHit).
// Report: outputs/Data host - Croak kit gate.json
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
using DataHost.Kits.Croak;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class CroakGate
{
    static TextWriter Out;
    static readonly string[] V409 = { "240402-051833", "240724-044201", "240725-043318", "250728-062729", "251029-045443" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, DashStopPayload = 390104445;
    const string Champion = "Ranid";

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
        public double Health = double.NaN, Energy, Damage, DmgStat = double.NaN; public bool HaveStats;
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
        // IKitWorld (optional host surface): vitals, counters. Objects are not exposed by this gate.
        public bool TryCharacter(EntityId id, out KitCharacterInfo info)
        {
            Char c; info = default(KitCharacterInfo); if (!Chars.TryGetValue(id, out c)) return false;
            info = new KitCharacterInfo { Id = id, TypeId = c.E.TypeId, Team = c.Team, Health = (float)F(c.E, "Health", 0), MaxHealth = (float)F(c.E, "MaxHealth", 0), MaxRecoveryHealth = (float)F(c.E, "MaxRecoveryHealth", 0), Shield = (float)F(c.E, "Shield", 0), Energy = (float)F(c.E, "Energy", 0), IsDead = c.Dead };
            return true;
        }
        public IEnumerable<KitObject> Objects(EntityId owner, EntityId target, int typeId) { return Enumerable.Empty<KitObject>(); }
        public bool TryObject(EntityId id, out KitObject obj) { obj = null; return false; }
        /// <summary>Counter / block buffs that negate a direct hit (Bakko gate list); DivineShieldBuff is directional (150 deg around the holder's aim).</summary>
        public bool IsCountering(EntityId target, EntityId attacker, int sourceType)
        {
            foreach (var b in BuffsOn(target))
            {
                string n = Name(Cat, b.TypeId);
                if (!CounterNames.Contains(n)) continue;
                if (n != "DivineShieldBuff") return true;
                Char tc, ac; if (!Chars.TryGetValue(target, out tc) || !Chars.TryGetValue(attacker, out ac) || !tc.Aim.HasValue || !tc.HasPos || !ac.HasPos) return true;
                var to = ac.Pos - tc.Pos; if (V2.Len(to) < 1e-3f) return true;
                if (RetailGeometry.AngleDeg(tc.Aim.Value, to) <= 75f) return true;
            }
            return false;
        }
    }
    static readonly HashSet<string> CounterNames = new HashSet<string>(StringComparer.Ordinal) { "Parry", "DivineShieldBuff", "ArcaneBarrierBuff", "SkyStrikeCounter" };
    /// <summary>Host rule: a direct hit on a countering target is negated (no OnHit; counted).</summary>
    static bool Negated(Ctx ctx, Live l, EntityId target)
    {
        if (l.O == null || !ctx.IsCountering(target, l.Owner, l.O.Type.Id)) return false;
        T.Add("(negated by a counter buff: no OnHit)|" + l.Type, true); return true;
    }
    sealed class Live
    {
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Throw Th; public EntityId Owner;
        public HashSet<EntityId> MeleeSeen;
        /// <summary>Piercing dash: host contact finder state (DashSweep on a shadow object), first predicted contact tick and recorded hit tick per target.</summary>
        public KitObject Geo; public Dictionary<EntityId, int> GeoT, RecT;
    }
    static readonly HashSet<string> PiercingDashes = new HashSet<string>(StringComparer.Ordinal) { "NoxiousLunge", "FrogSlice", "FrogSliceNew", "VenomWind" };
    /// <summary>Dash contacts fed to the scripts: the recorded hit (EffectEventSpell pair on the target) for the lunge family (true), or the
    /// host contact finder (DashSweep rule) for all. Venom Wind has no hit effect on the wire and always uses the finder.</summary>
    static bool SeedDashHits = true;
    /// <summary>Venom Wind contacts are tested on the step just made (post-move) with Radius + DashSlack + VenomExtra (measured).</summary>
    static bool VenomCurrentStep = false; static float VenomExtra = 0.3f;

    static readonly Dictionary<EntityId, RetailType> LastCauseType = new Dictionary<EntityId, RetailType>();
    static KitEffect Marker(Live l) { return new KitEffect { Kind = (KitEffectKind)(-1), Cause = l.O != null ? l.O.Id : Id(l.E), Note = l.Type }; }
    static Vector2 CurrentPos(Char c) { var m = c.E.Movement; if (m != null && m.HasPosition) return m.Position; var fp = Vec(c.E, "Position"); return fp ?? c.Pos; }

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
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Croak kit gate.json");

        NetworkSchema schema;
        try { schema = NetworkSchema.LoadClient(dataDir, new NetworkSchemaOptions { GameplayVersion = 409 }); }
        catch (IOException ex)
        {
            // NetworkSchema.LoadNames opens Gameplay.go.bin without read sharing: another gate holding it makes this one fail. Load a private copy.
            Out.WriteLine("v409 data busy (" + ex.Message.Split('\n')[0].Trim() + "); loading a temp copy");
            string tmp = Path.Combine(Path.GetTempPath(), "croakgate-v409-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            CopyDir(dataDir, tmp);
            schema = NetworkSchema.LoadClient(tmp, new NetworkSchemaOptions { GameplayVersion = 409 });
        }
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        CroakKit.Install(cat);
        var D = CroakKit.Data;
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
            var chars = new Dictionary<EntityId, Char>(); var croak = new HashSet<EntityId>();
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
                        if (e.TypeName == Champion) croak.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                if (croak.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                {
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !croak.Contains(o.Value)) continue;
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
                foreach (var f in croak) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue) ctx.Aim[f] = fc.Aim.Value; }

                // --- observations this tick
                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    if (o == null) continue;
                    EntityId champ;
                    if (croak.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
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
                    if (ThrowDef.IsThrow(type) && type.Path != null && type.Path.StartsWith(CroakData.Folder, StringComparison.Ordinal))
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
                    l.O = ko; l.S = s; objects++; LastCauseType[ko.Id] = type;
                    if (PiercingDashes.Contains(type.Name))
                    {
                        l.Geo = new KitObject { Type = type, Id = ko.Id, Owner = champ, Team = ko.Team, SpawnMillis = t.Ms, State = new StateBag() };
                        l.GeoT = new Dictionary<EntityId, int>(); l.RecT = new Dictionary<EntityId, int>(); DashSweep.Start(ctx, l.Geo);
                    }
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts: melee hit lists (recorded seed), throw landings (Throw component), piercing dashes
                var struckNow = new HashSet<string>();
                foreach (var l in live.Values.ToList())
                {
                    if (l.Th != null && !l.Th.Removed)
                    {
                        var land = l.Th.Tick(ctx);
                        if (land != null && l.O != null)
                            foreach (var h in land.Affected)
                            {
                                var view = ctx.Views.FirstOrDefault(v => v.Id == h.Target); if (view.Id != h.Target) continue;
                                struckNow.Add(l.Owner + ">" + h.Target);
                                if (view.Team != l.O.Team && Negated(ctx, l, view.Id)) continue;
                                ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, land.Target);
                            }
                    }
                    if (l.O != null && MeleeDef.IsMelee(l.O.Type) && (t.Spawned.Contains(l.E) || t.Updated.Contains(l.E)))
                    {
                        if (l.MeleeSeen == null) l.MeleeSeen = new HashSet<EntityId>();
                        foreach (var tid in Hits(l.E))
                        {
                            if (!l.MeleeSeen.Add(tid)) continue;
                            var view = ctx.Views.FirstOrDefault(v => v.Id == tid);
                            if (view.Id != tid) continue;
                            if (!t.Spawned.Contains(l.E)) Measure(l.Type + " melee hit after spawn (ticks)", (t.Ms - l.O.SpawnMillis) / 34.0);
                            struckNow.Add(l.Owner + ">" + tid);
                            if (view.Team != l.O.Team && Negated(ctx, l, view.Id)) continue;
                            ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
                        }
                    }
                }
                foreach (var l in live.Values.ToList())
                {
                    if (l.Geo == null || (l.Type == "VenomWind" && VenomCurrentStep)) continue;
                    // host contact finder: DashSweep rule (start of tick, owner's previous step vs pre-move enemy poses)
                    foreach (var cv in DashSweep.Contacts(ctx, l.Geo, l.O.Type.Single("Radius") + (l.Type == "VenomWind" ? VenomExtra : 0)))
                    {
                        if (!l.GeoT.ContainsKey(cv.Id)) l.GeoT[cv.Id] = t.Number;
                        if ((!SeedDashHits || l.Type == "VenomWind") && !Negated(ctx, l, cv.Id)) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, cv, cv.Position); }
                    }
                    // recorded hits: Croak-owned EffectEventSpell on an enemy this tick that no melee/throw of his explains
                    foreach (var e in spawnedOwned)
                    {
                        if (e.TypeName != "EffectEventSpell") continue;
                        var tg = Ref(e, "Target"); EntityId ch; Char tc;
                        if (tg == null || !owned.TryGetValue(Id(e), out ch) || ch != l.Owner || !chars.TryGetValue(tg.Value, out tc) || tc.Team == l.O.Team) continue;
                        if (struckNow.Contains(l.Owner + ">" + tg.Value) || l.RecT.ContainsKey(tg.Value)) continue;
                        l.RecT[tg.Value] = t.Number;
                        if (SeedDashHits && l.Type != "VenomWind") { var view = ctx.Views.FirstOrDefault(v => v.Id == tg.Value); if (view.Id == tg.Value && !Negated(ctx, l, view.Id)) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position); } }
                    }
                }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l) || l.Geo == null || l.Type == "VenomWind") continue;
                    foreach (var r in l.RecT)
                    {
                        int gt; bool ok = l.GeoT.TryGetValue(r.Key, out gt) && Math.Abs(gt - r.Value) <= 1;
                        if (l.GeoT.ContainsKey(r.Key)) Measure(l.Type + " contact tick: finder - recorded", gt - r.Value);
                        Check(l.Type, "contact:recordedHitFound(+-1 tick)", ok, "t" + r.Value + " recorded hit on " + r.Key + "; finder " + (l.GeoT.ContainsKey(r.Key) ? "t" + gt : "none"));
                    }
                    foreach (var gk in l.GeoT) if (!l.RecT.ContainsKey(gk.Key))
                    {
                        Char tc; bool vis = chars.TryGetValue(gk.Key, out tc) && tc.Visible;
                        if (vis) Check(l.Type, "contact:noExtra", false, "t" + gk.Value + " finder contact on " + gk.Key + " not recorded");
                    }
                    if (l.RecT.Count + l.GeoT.Count == 0) T.Add(l.Type + "|contact:noExtra", true);
                    else foreach (var gk in l.GeoT) if (l.RecT.ContainsKey(gk.Key)) T.Add(l.Type + "|contact:noExtra", true);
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
                // Venom Wind contacts on the step just made (post-move owner pose vs pre-move enemy poses)
                if (VenomCurrentStep)
                    foreach (var l in live.Values.ToList())
                    {
                        if (l.Geo == null || l.Type != "VenomWind") continue;
                        foreach (var cv in DashSweep.Contacts(ctx, l.Geo, l.O.Type.Single("Radius") + VenomExtra))
                            if (!Negated(ctx, l, cv.Id)) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, cv, cv.Position); }
                    }
                // Frog Leap landing targets (script area) vs the recorded hit effects on the landing tick
                foreach (var l in live.Values.ToList())
                {
                    if (l.O == null || (l.Type != "FrogLeap" && l.Type != "FrogLeapRecast") || !l.O.Get("landed", false) || l.O.Get("landChecked", false)) continue;
                    l.O.Scratch["landChecked"] = true;
                    var pred = new HashSet<EntityId>(ctx.Effects.Where(x => x.Kind == KitEffectKind.Damage && x.Cause == l.O.Id).Select(x => x.Target));
                    var rec = new HashSet<EntityId>();
                    foreach (var e in spawnedOwned)
                    {
                        if (e.TypeName != "EffectEventSpell") continue; var tg = Ref(e, "Target"); EntityId ch; Char tc;
                        if (tg == null || !owned.TryGetValue(Id(e), out ch) || ch != l.Owner || !chars.TryGetValue(tg.Value, out tc) || tc.Team == l.O.Team || struckNow.Contains(l.Owner + ">" + tg.Value)) continue;
                        rec.Add(tg.Value);
                    }
                    Vector2 lp; ctx.TryPosition(l.Owner, out lp);
                    foreach (var x in rec.Union(pred)) { Char tc; if (chars.TryGetValue(x, out tc)) { Vector2 q; ctx.TryPosition(x, out q); Measure(l.Type + " landing dist " + (rec.Contains(x) ? "hit" : "miss") + (tc.Visible ? "" : " (hidden)"), V2.Dist(q, lp)); } }
                    Count(l.Type + " landing: recorded targets " + rec.Count + ", cone candidates " + pred.Count);
                    var ldir = l.O.State.Vec("Direction");
                    Func<EntityId, string> geo = x => { Char tc; Vector2 q; if (!chars.TryGetValue(x, out tc) || !ctx.TryPosition(x, out q)) return x + "?"; var v = q - lp; return x + "(d" + V2.Dist(q, lp).ToString("0.00") + " a" + RetailGeometry.AngleDeg(ldir, v).ToString("0") + (tc.Visible ? "" : " H") + (tc.UnHitable ? " U" : "") + ")"; };
                    var near = chars.Values.Where(x => x.Team != l.O.Team && x.HasPos && !rec.Contains(x.Id) && !pred.Contains(x.Id)).Select(x => x.Id).Where(x => { Vector2 q; return ctx.TryPosition(x, out q) && V2.Dist(q, lp) < 3; }).ToList();
                    Check(l.Type, "landing:targets", pred.SetEquals(rec), "t" + t.Number + " predicted {" + string.Join(",", pred.Select(geo)) + "} recorded {" + string.Join(",", rec.Select(geo)) + "} near {" + string.Join(",", near.Select(geo)) + "}");
                }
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
                if (TraceRec == rn && t.Number >= TraceFrom && t.Number <= TraceTo) Trace(ctx, t, croak, chars, spawnedOwned, removedBy, owned, cat);
                Compare(ctx, t, croak, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D);
                // 6. mirrors
                foreach (var r in t.Removed)
                {
                    if (r.Final == null) continue; KitBuffView bv;
                    if (buffEnt.TryGetValue(r.Final, out bv)) { buffEnt.Remove(r.Final); List<KitBuffView> lst; if (buffs.TryGetValue(bv.Target, out lst)) lst.RemoveAll(x => x.Id == bv.Id); }
                }
                foreach (var e in t.Spawned)
                {
                    var tg = Ref(e, "Target"); if (tg == null || !e.Has("Duration")) continue;
                    var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0), Stacks = Math.Max(1, (int)F(e, "Stacks", 1)) };
                    buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                }
                Advance(chars, t);
            }
            Out.WriteLine(rn + ": Ranid " + string.Join(",", croak) + " ticks " + ticks + " releases " + releases + " scripted objects " + objects);
            if (croak.Count > 0) GateEvidence.Used(file, GateEvidence.Version);
            if (croak.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "gameplayVersion", hdr.GameplayVersion }, { "map", hdr.Map }, { "ranid", croak.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "releases", releases }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => Name(cat, x)).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    // --trace <replay>:<fromTick>-<toTick>: per-tick research timeline (stat deltas, owned spawns/removals, melee hits, predictions).
    static string TraceRec; static int TraceFrom, TraceTo; static bool TraceDist = true, TraceAllBuffs = Environment.GetEnvironmentVariable("CROAK_TRACE_ALLBUFFS") == "1";
    static void Trace(Ctx ctx, ReplayTick t, HashSet<EntityId> croak, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat)
    {
        var sb = new StringBuilder("T" + t.Number + " ms" + t.Ms);
        foreach (var a in croak) { Char c; if (!chars.TryGetValue(a, out c)) continue; double dd = F(c.E, "Damage", 0) - c.Damage, de = F(c.E, "Energy", 0) - c.Energy; if (Math.Abs(dd) > 1e-3 || Math.Abs(de) > 1e-3) sb.Append(" [" + a + " dDmg " + dd.ToString("0.##") + " dEn " + de.ToString("0.##") + "]"); }
        foreach (var c in chars.Values) { if (double.IsNaN(c.Health)) continue; double dh = F(c.E, "Health", c.Health) - c.Health; if (Math.Abs(dh) > 1e-3) sb.Append(" hp" + c.Id + (croak.Contains(c.Id) ? "*" : "") + ":" + c.E.TypeName + "/T" + c.Team + "=" + dh.ToString("0.##") + "(" + c.Health.ToString("0.#") + "/" + F(c.E, "MaxHealth", 0).ToString("0") + " rec " + F(c.E, "MaxRecoveryHealth", -1).ToString("0.#") + ")"); }
        foreach (var kv in ctx.Buffs) foreach (var b in kv.Value) if (croak.Contains(b.Owner) || croak.Contains(kv.Key) || TraceAllBuffs) sb.Append(" ~" + Name(cat, b.TypeId) + "@" + kv.Key);
        foreach (var e in spawnedOwned) sb.Append(" +" + e.TypeName + Id(e) + (Ref(e, "Target") != null ? "->" + Ref(e, "Target") : ""));
        foreach (var kv in removedBy) { EntityId ch; if (owned.TryGetValue(Id(kv.Key), out ch)) sb.Append(" -" + kv.Key.TypeName + Id(kv.Key) + "(" + string.Join(",", kv.Value.Record.Fields.Select(f => f.Name ?? f.Hash.ToString())) + ")"); }
        foreach (var e in t.Spawned.Concat(t.Updated)) { EntityId ch; if (owned.TryGetValue(Id(e), out ch) && e.Has("TargetsHit")) { var h = Hits(e); if (h.Count > 0) sb.Append(" " + e.TypeName + Id(e) + "hits{" + string.Join(",", h) + "}"); } }
        string cause = "?"; foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } sb.Append(" P:" + cause + ":" + e.Kind + (e.TypeId != 0 ? ":" + Name(cat, e.TypeId) : "") + (e.Amount != 0 ? ":" + e.Amount : "") + "->" + e.Target); }
        foreach (var a in croak) { Char c; if (chars.TryGetValue(a, out c) && c.HasPos) { sb.Append(" pos" + a + "=" + c.Pos.X.ToString("0.00") + "," + c.Pos.Y.ToString("0.00")); if (TraceDist) foreach (var o in chars.Values) if (o.Team != c.Team && o.HasPos) sb.Append(" d" + o.Id + "=" + V2.Dist(o.Pos, c.Pos).ToString("0.00") + "/r" + o.Radius.ToString("0.0") + (o.UnHitable ? "U" : "") + (o.Visible ? "" : "H")); } }
        Out.WriteLine(sb.ToString());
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
        if (p[0] == "VenomCurrentStep") { VenomCurrentStep = p[1] == "1"; return; }
        if (p[0] == "VenomExtra") { VenomExtra = float.Parse(p[1], Inv); return; }
        if (p[0] == "SeedDashHits") { SeedDashHits = p[1] == "1"; return; }
        var f = typeof(CroakKit.Measured).GetField(p[0]);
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
            var ad = Vec(e, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) c.Aim = V2.Norm(ad.Value); c.DmgStat = F(e, "Damage", c.DmgStat); c.Health = F(e, "Health", c.Health); c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.Dead = F(e, "IsDead", 0) != 0 || F(e, "Health", 1) <= 0; c.UnHitable = F(e, "IsUnHitable", 0) != 0;
        }
    }

    // ------------------------------------------------------------ comparison
    /// <summary>Croak-owned spawns that no kit script predicts by design (cast pipeline / generic objects).</summary>
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) { "FrogLeap", "FrogLeapRecast", "NoxiousLunge", "FrogSlice", "FrogSliceNew", "VenomWind", "NewCamouflage", "LesserNewCamouflage",
        "ToxinBlades", "RecastBuff", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> croak, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, CroakData D)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };

        foreach (var a in croak)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0);
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy;
            var mine = c.Pending.Concat(effects.Where(kv => kv.Value.Source == a)).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.E.TypeName == "ArenaDummy"; };
            foreach (var g in mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target)).GroupBy(kv => kv.Value.Target))
            {
                Char dc = chars[g.Key]; double drop = dc.Health - F(dc.E, "Health", dc.Health); double want = g.Sum(kv => kv.Value.Amount);
                var causes = g.Select(kv => kv.Key).Distinct().ToList();
                if (double.IsNaN(drop)) continue;
                Check(causes.Count == 1 ? causes[0] : "(mixed)", "damage(dummy health)", Math.Abs(drop - want) < 0.11 || (drop > 0 && F(dc.E, "Health", 1) <= 0.01), "t" + t.Number + " dummy " + g.Key + " drop " + drop + " predicted " + want);
            }
            mine = mine.Where(kv => !(kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target))).ToList();
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Sum(kv => kv.Value.Amount);
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < StatTol, "t" + t.Number + " " + a + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount + "->" + kv.Value.Target + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? (dd < 0.001 ? "(none predicted, no damage: hit objects not on the wire)" : "(none predicted)") : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " " + a + " dEnergy " + de.ToString("0.##") + " predicted " + pe);
            }
            c.Damage = dmg; c.Energy = en;
        }

        // heals: target Health rise this tick vs predicted heal (only targets updated this tick; no damage predicted on them)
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
            Check(kv.Key, "buff:" + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || CastObjects.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType");
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + Name(cat, ab));
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // consumption
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            bool rec = removedBy.Keys.Any(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec, "t" + t.Number + " predicted consume of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
        }
        foreach (var kv in removedBy)
        {
            var e = kv.Key; if (e.TypeId != D.TwinStrikesBuff.Id) continue;
            EntityId champ; if (!owned.TryGetValue(Id(e), out champ)) continue;
            if (kv.Value.Record.Fields.Count != 0) continue;   // Duration / replaced
            bool pred = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveBuff && x.Value.TypeId == e.TypeId && x.Value.Target == Ref(e, "Target"));
            Check("recall:consume " + e.TypeName, "explained", pred, "t" + t.Number + " recorded consumption of " + e.TypeName + " on " + Ref(e, "Target"));
        }
    }

    /// <summary>Damage stats arrive at 0.1 precision.</summary>
    const double StatTol = 0.101;
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"BladeStrike","Strikes","script","melee hit list (Strikes); Damage 6 + EnergyGain 3 per enemy character; Toxin Blades: +BonusDamage 2 (+FrenzyBonusDamage 1 with Toxin Tipped), Toxin on hit, Croak heals BonusHealing 2; Twin Strikes: +2 for MaxHits 3 swings (consumed)","BladeStrike"},
        new[]{"BladeStrikeSecond","Strikes","script","same script (Damage 6)","BladeStrikeSecond"},
        new[]{"BladeStrikeCharged","Strikes","script","Rage-charged strike: first enemy hit grants AttackHasteBuff 0.7 s; Damage 12 + EnergyGain 6 (+Toxin Blades); from stealth: Stun 1 s and the Venom Strike debuff","BladeStrikeCharged"},
        new[]{"ToxinMuck","Strikes","script","Throw landing (Strikes Throw, kit rule: affects enemies + allies); per enemy: Damage 6, Croak heals Healing 6, Toxin (characters), EnergyGain 5 (characters); allies not healed","ToxinMuck"},
        new[]{"Toxin","Effects","script","Ticks 4 over 5 s (Effects timing): (Damage 8 + Lethal Toxins 4) / 4 per tick; Mending Toxin heals Croak (Healing 8 + HealingBonus 8) / 4 per tick","Toxin"},
        new[]{"FrogLeap","Movement","script","TravelBuff leap (Movement); lands on the first tick with age >= Duration 0.55 (post-move): one enemy in the Radius 1.6 / Angle 90 cone (smallest angle) takes Damage 16 + EnergyGain 5; Jungle Toad heals 12 on a hit; Twin Strikes buff on landing","FrogLeap"},
        new[]{"FrogLeapRecast","Movement","script","same script (recast)","FrogLeapRecast"},
        new[]{"NoxiousLunge","Movement","script","piercing Dash (Movement); host dash contacts (OnHit): Damage 14 once per enemy, EnergyGain 4 per character; contact rule = DashSweep (previous step, Radius 1 + 0.3)","NoxiousLunge"},
        new[]{"FrogSliceNew","Movement","script","Frog Slice (new) rite dash; same script, Damage 14 + rite BonusDamage 4 = 18","FrogSliceNew"},
        new[]{"FrogSlice","Movement","script","old Frog Slice rite dash; same script (no v409 evidence)","FrogSlice"},
        new[]{"VenomWind","Movement","script","EX piercing Dash; contacts (DashSweep previous step, Radius 1 + 0.6) get VenomWindDebuff 2 s; Momentum haste buff when the dash ends","VenomWind"},
        new[]{"VenomWindDebuff","Effects","script","Damage 6 on the frame after spawn, at age 0.87 s and 1.81 s (measured, not Ticks nominal 1/2 s); on Duration expiry AreaDamage 38 to every enemy within Radius 2 of the holder","VenomWindDebuff"},
        new[]{"NewCamouflage","Effects","script","stealth buff; GradualHaste on Croak at spawn (1 s / 0.4; Time To Strike: 2 s / 0.45); Slippery Skin buff (no evidence)","NewCamouflage"},
        new[]{"LesserNewCamouflage","Effects","script","Invisible Leap lesser stealth (no v409 evidence)","LesserNewCamouflage"},
        new[]{"TwinStrikesBuff","Effects","script","+BonusDamage 2 on Blade Strike hits, consumed after MaxHits 3 swings","TwinStrikesBuff;recall:consume TwinStrikesBuff;recall:TwinStrikesBuff"},
        new[]{"BladeStrikeHasteBuff","Effects","exception","AttackHaste: slot 1 -> BladeStrikeHasteAbility for 0.7 s (cast pipeline swap); applied by BladeStrikeCharged","recall:BladeStrikeHasteBuff"},
        new[]{"ToxinBlades","Effects","exception","owner buff read by the Blade Strike scripts (EX: EnergyCost 25, Duration 5)","recall:ToxinBlades"},
        new[]{"Stun","Effects","generic","Stun 34 from BladeStrikeCharged (BuffType, StunDuration)","recall:Stun"},
        new[]{"VenomStrikeUpgradeDebuff","Effects","script","Venom Strike rite debuff from a stealth charged strike","recall:VenomStrikeUpgradeDebuff"},
        new[]{"GradualHaste","Effects","generic","haste ramp (Effects fold) applied by the Camouflage script","recall:GradualHaste"},
        new[]{"VenomWindMomentumBuff","Effects","script","Momentum rite haste on Venom Wind end","recall:VenomWindMomentumBuff"},
    };
    static readonly string[][] RiteTable = {
        new[]{"LethalToxinsUpgrade","script","Toxin tick = (Damage + DurationBonusDamage 4) / TickCount (3 per tick); SlowFactor 0.12 not observed on the wire","equipped (4 of 5 recordings)"},
        new[]{"MendingToxinUpgrade","script","each enemy Toxin tick heals Croak (Healing + HealingBonus) / TickCount = 4","equipped"},
        new[]{"ToxinTippedUpgrade","script","Blade Strike +FrenzyBonusDamage 1 while Toxin Blades lives (Duration 2 / ToxinBladesSlashes 6 not modelled)","equipped"},
        new[]{"FrogSliceNewUpgrade","script","ability swap NoxiousLunge -> FrogSliceNew (Rites engine); +BonusDamage 4 per contact","equipped"},
        new[]{"JungleToadUpgrade","script","Frog Leap landing that hits heals Croak 12","equipped"},
        new[]{"TwinStrikesUpgrade","script","Frog Leap landing grants TwinStrikesBuff 3 s (+2 on 3 swings)","equipped"},
        new[]{"VenomStrikeUpgrade","script","stealth charged strike applies VenomStrikeUpgradeDebuff 2 s (AreaDamage 8 / Radius 2 on it not modelled)","equipped"},
        new[]{"MomentumUpgrade","script","VenomWindMomentumBuff 4 s on Croak when Venom Wind ends","equipped"},
        new[]{"TimeToStrikeUpgrade","script","Camouflage GradualHaste lasts HasteDuration 2 s (HasteFactor 0.45)","equipped"},
        new[]{"TrickeryUpgrade","exception","Noxious Lunge hit: Camouflage cooldown -1.5 s (cooldowns not on the wire)","equipped, not observable"},
        new[]{"SpitSpitSpitUpgrade","generic","ability charges / EX swap Toxin Muck -> Sludge Spit (cast pipeline); no SludgeSpit release in v409","equipped, no release"},
        new[]{"NoxiousReactionUpgrade","script","Noxious Lunge hit: NoxiousReactionDebuffType (Immobilize) 1 s","v410 confirmed: Immobilize 10/10 + duration 10/10"},
        new[]{"MaimingCutUpgrade","script","Frog Leap hit: DebuffType 1.2 s","no v409 evidence"},
        new[]{"SlipperySkinUpgrade","script","Camouflage: SlipperySkinBuff 2.5 s","no v409 evidence"},
        new[]{"InvisibleLeapUpgrade","exception","Frog Leap: LesserNewCamouflage 1 s (spawn point unmodelled)","no v409 evidence"},
        new[]{"ExpendUpgrade","exception","charged strike consumes Toxin (rule unknown)","no v409 evidence"},
        new[]{"CutToTheChaseUpgrade","exception","Camouflage +1 s (Duration from data on the wire)","no v409 evidence"},
        new[]{"FrogSliceUpgrade","exception","ability swap -> FrogSlice; WeakenType on hit (not modelled)","no v409 evidence"},
        new[]{"FrogStrikeUpgrade","exception","Frog Leap from stealth +2 / Stun 1 s (FrogStrikeBuff) not modelled","no v409 evidence"},
    };

    static readonly List<string> Findings = new List<string> {
        "Croak's retail folder is Characters\\Ranid (champion type Ranid 1208445212 = ledger Croak id). No v410 recording has a Ranid; the five v409 recordings (240402-051833, 240724-044201, 240725-043318, 250728-062729, 251029-045443; 21 Ranid entities, 2,247 releases) decode with dataserver/data/v409 and are scored against the v410 catalog constants (v409 gameplay = v410).",
        "Toxin: per-tick damage is (Damage 8 + Lethal Toxins DurationBonusDamage 4) / TickCount 4 = 3 (2 without the rite); Mending Toxin heals Croak (Healing 8 + HealingBonus 8) / 4 = 4 on every enemy Toxin tick. Tick times are the Effects Ticks timing (k * 5/4 s, one-frame look-ahead). Toxin goes on enemy characters only (MirrorImage / RiteOfDeathNight objects none; ThePrestige twice, unmodelled).",
        "Toxin Muck: the landing (Strikes Throw on the synced seed: 222/222 landing ticks) damages enemies 6, heals Croak Healing 6 per damaged enemy (objects included, two targets = +12; allies in the area are not healed), applies Toxin and gives EnergyGain 5 per enemy character (not once per throw).",
        "Charged Blade Strike: AttackHasteBuff (slot swap) only when it hits an enemy character (switch off: 142/208); Stun 1 s and Venom Strike only from stealth (NewCamouflage live at release; 55/55 Stun spawns explained). Direct hits on a countering target (Ulric's DivineShieldBuff facing Croak, 150 deg) are negated: no damage, no energy.",
        "Toxin Blades: +BonusDamage 2 and Toxin on every Blade Strike hit, Croak heals BonusHealing 2 per hit; with Toxin Tipped each hit deals FrenzyBonusDamage 1 more (9 = 6 + 2 + 1, 15 = 12 + 2 + 1).",
        "Frog Leap: lands on the first tick with age >= Duration 0.55 s (post-move; the object lives on for PostWaitTime 0.15: removal +4 ticks); the RecastBuff, the Twin Strikes buff and the hit appear on that tick. It hits at most one enemy: 373 landings never show two recorded hit effects. A Radius 1.6 / Angle 90 cone around the synced Direction at the landing pose, picking the smallest angle, matches 349/373 landing target sets (all cone candidates: 343/373; circle of Radius at the landing pose: 298/373). Jungle Toad heals 12 only on a hit.",
        "Piercing dashes (Noxious Lunge, Frog Slice New): contacts are host events. A swept circle on the owner's previous step at the start of a tick (pre-move enemy poses), Radius 1 + 0.3, without the target's SpellCollisionRadius, finds 131/135 recorded hits within one tick (median offset 0) and 195/208 without extra contacts. Damage lands once per enemy; Frog Slice New deals 14 + rite BonusDamage 4 = 18. EnergyGain per enemy character. Contacts fed to the scripts in the gate are the recorded hit effects (EffectEventSpell pair on the target), the same way melee uses the recorded TargetsHit.",
        "Venom Wind: no hit effect on the wire, so contacts come from the finder (previous step, Radius 1 + DashSlack 0.3 + VenomExtra 0.3 measured: 17/20 debuffs on the right tick; the post-move step is worse at every radius). VenomWindDebuff deals Damage 6 on the frame after its spawn and when its age reaches 0.87 s and 1.81 s (26 and 54 world ticks in 4/4 traced windows; nominal TickOnImpact times would be 1.0 / 2.0 s), then AreaDamage 38 to every enemy within Radius 2 of the holder on its Duration expiry (two enemies = 76). Momentum's haste buff is granted on the dash's removal tick.",
        "Camouflage: GradualHaste 1 s (HasteFactor 0.4) on Croak on the spawn tick; with Time To Strike 2 s / 0.45 (140/140 spawns, 140/140 durations).",
        "Scoring: Croak's Damage stat ignores ArenaDummy targets (warm-up): dummy hits are scored on the dummy's Health drop. Warm-up melee objects are not on the wire: 234 energy rises without a damage rise are listed as '(none predicted, no damage: hit objects not on the wire)'. Heals are scored on the target's Health rise when the recoverable ceiling (min(MaxHealth, MaxRecoveryHealth)) leaves room; a few heals arrive x0.75 (healing reduction on Croak, not modelled).",
        "Residuals: 41 '(none predicted)' damage rises are mostly Frog Slice / leap hits whose contact the finder placed a tick away or on a hidden target; Venom Wind debuff ticks on hidden holders; VenomWindDebuff tick timing is measured, not derived.",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Movement/Displacement: a piercing-dash contact finder (every enemy once, swept circle on the owner's previous step at the start of a tick, Radius + slack, no target SpellCollisionRadius; measured here 131/135) and an OnHit host event for it. FindContact returns only the first contact and adds the target radius.",
        "Movement/TravelBuff: a landing event for leaps (first tick with age >= Duration, post-move) so the host can run the landing area; Frog Leap's single-target cone pick should be a rule there (AreaMelee-like with MaxTargets 1).",
        "Effects/Ticks: VenomWindDebuff ticks at 0.87 / 1.81 s instead of the nominal 1 / 2 s (TickOnImpact, Duration 2, TickCount 3); the Ticks component should be checked against it (spec B7 notes a ~2 percent shortfall elsewhere, this is 12 percent).",
        "Effects: per-buff tick magnitude (B8) - Toxin uses (Damage + rite bonus) / TickCount; the BuffCatalog could carry a 'magnitude split' flag per buff.",
        "Net/NetworkSchema.LoadNames: open Gameplay.go.bin with FileShare.Read; two gates loading data/v409 at the same time fail with IOException (CroakGate falls back to a temp copy).",
        "KitApi (additive): KitEffect Heal with Note is used for owner self-heals (Mending Toxin, Muck drain, Toxin Blades, Jungle Toad); hosts must apply Heal to Target with the recoverable-health ceiling.",
        "Host contract: IsCountering for directional counters needs the counter's facing (DivineShieldBuff: holder aim, 150 deg) - the gate implements it from AimDirection.",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(';');
            var keys = T.C.Keys.Where(k => prefixes.Any(p => k.StartsWith(p + "|", StringComparison.Ordinal))).ToList();
            GateEvidence.Row(keys);
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = n == 0 ? row[2] + ", no v409 checks" : 100.0 * p2 / n >= 95 ? row[2] + ", gated" : row[2] + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(26) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        foreach (var kv in T.C.Where(kv => !KitTable.Any(r => r[4].Split(';').Any(p => kv.Key.StartsWith(p + "|", StringComparison.Ordinal)))))
            Out.WriteLine("  other " + kv.Key + " " + kv.Value[1] + "/" + kv.Value[0]);
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p10", Math.Round(l[(int)(l.Count * 0.1)], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = CroakKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(CroakKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Croak kit scripts (dataserver/Kits/Croak; retail folder Characters\\Ranid, champion type Ranid 1208445212) replay-seeded against the five v409 recordings with a Ranid (decoded with dataserver/data/v409; v409 gameplay = v410). Effects predicted by the scripts are compared with the recorded server on the same tick. Melee hit lists use the recorded TargetsHit; Toxin Muck landings use the Strikes Throw component on the recorded spawn seed; Frog Leap landings and dash contacts are found by the scripts from mirrored poses." },
            { "summary", new Dictionary<string, object> { { "byVersion", GateEvidence.Summary() }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "replays", replays }, { "counts", Counts }, { "measuredSwitches", measured }, { "kitTable", table }, { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] }, { "evidence", r[3] } }).ToList() },
            { "otherObjects", cat.Types.Where(x => x.Path != null && x.Path.StartsWith(CroakData.Folder, StringComparison.Ordinal) && !KitTable.Any(r => r[0] == x.Name) && !RiteTable.Any(r => r[0] == x.Name)).OrderBy(x => x.Name).Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "Ranid" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : "no v409 evidence (legacy / rite variant)" } }).ToList() }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes. recall:* rows count recorded Croak-owned spawns / consumptions explained by a prediction on the same tick." } };
        Out.WriteLine(GateEvidence.Line());
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        foreach (var kv in Counts) Out.WriteLine("count " + kv.Key + " " + kv.Value);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        if (outPath != "-") File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p10 " + ((Dictionary<string, object>)dist[kv.Key])["p10"] + " p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"] + " n=" + kv.Value.Count);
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
