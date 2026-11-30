// RuhKaanGate.exe [gameRoot] [out.json|-] [--replays a,b] [--replays-dir <dir>[,<dir>]] [--variant name=value ...] [--debug] [--names id,id] [--trace rec:from-to]
// 2026-11-30: reads every v409 AND v410 recording with the champion (v410 with the retail schema NetworkSchema.Default) plus any
// --replays-dir folder (e.g. a friend's recordings of the same matches: a recording of a match already counted replaces it only when its
// client played this champion, otherwise it is dropped; Kits/Tools/GateEvidence.cs). Report summary.byVersion = v409 / v410 / combined.
// Statements below that say "no v410 recording" predate this; the v410 evidence notes are in the report findings and dataserver/README.md.
// Replay-seeded gate for the Ruh Kaan kit scripts (Kits/RuhKaan/RuhKaanKit.cs; retail folder Characters\Harbinger, champion type Harbinger
// 550061327 = ledger Ruh Kaan id) on the v409 recordings with a Harbinger (240403-053732, 250728-062729 installed; 260424-143941,
// 260428-175134, 260502-144920 in Old 9\ClientReplays). No v410 recording has Ruh Kaan; v409 gameplay is identical to v410 (only
// SharedSeason types differ: outputs/Data host - v409 round trip.json), so the replays are decoded with the v409 schema (dataserver/data/v409)
// and scored against the v410 catalog constants.
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Ruh Kaan-owned object a script drives
// (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnNegated / OnMoved / OnRemoved like MatchSim would, and
// compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Ruh Kaan vs his Damage stat rise (dummies / unsynced: target Health drop)
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted self heals vs his Health rise (exact without incoming enemy damage, else consistent); ally heals vs the ally's rise
//   healing  : predicted heals vs his Healing stat rise
//   buffs    : predicted ApplyBuff (target, type) vs recorded Ruh Kaan-owned buff spawns on that target this tick (+ Duration)
//   knockback: predicted Knockback vs recorded spawn (type, Duration, TargetPosition distance)
//   consume  : predicted RemoveBuff vs recorded removal of that buff type on the target this tick
//   recall   : recorded Ruh Kaan-owned buff spawns explained by a prediction on the same tick
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
// Hit inputs (the host's component events): projectile hits = recorded removal Target; melee hits = recorded TargetsHit; Consume negations =
// enemy melee hit lists naming Ruh Kaan / enemy projectiles removed with Target = Ruh Kaan while his ConsumeBuff lives (OnNegated);
// Sinister Strike / Nether Void landings and Reaping Scythe ticks = the scripts' own areas from mirrored poses.
// Report: outputs/Data host - Ruh Kaan kit gate.json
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
using DataHost.Kits.RuhKaan;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class RuhKaanGate
{
    static TextWriter Out;
    /// <summary>The v409 recordings with a Harbinger (RuhKaanGate --discover).</summary>
    static readonly string[] V409 = { "240403-053732", "250728-062729", "260424-143941", "260428-175134", "260502-144920" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, DashStopPayload = 390104445, GuideContact = -613507725;
    const string Champion = "Harbinger";
    static bool Debug;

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
    static EntityId? Ref(EntityState e, string f) { GameValue v; if (e == null || !e.TryGet(f, out v)) return null; return ParseId(v.ToString()); }
    static double F(EntityState e, string f, double def = double.NaN)
    {
        GameValue v; if (!e.TryGet(f, out v)) return def;
        try { switch (v.Type) { case GameValueType.Float: { float x = v; return x; } case GameValueType.Int: { int x = v; return x; } case GameValueType.Bool: { bool x = v; return x ? 1 : 0; } } } catch { }
        return def;
    }
    static Vector2? Vec(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; var m = VecRx.Match(v.ToString()); if (!m.Success) return null; return new Vector2(float.Parse(m.Groups[1].Value, Inv), float.Parse(m.Groups[2].Value, Inv)); }
    static int TypeRef(EntityState e, string f)
    {
        GameValue v; if (!e.TryGet(f, out v)) return 0;
        if (v.Type == GameValueType.GameObjectTypeId) { try { return ((Gameplay.GameObjects.GameObjectTypeId)v).Id; } catch { } }
        var m = NumRx.Match(v.ToString()); return m.Success ? int.Parse(m.Value) : 0;
    }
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
        if (!pass && detail != null) { detail = Rec + " " + detail; List<string> l; if (!Fails.TryGetValue(obj + "|" + check, out l)) Fails[obj + "|" + check] = l = new List<string>(); if (l.Count < 12) l.Add(detail); }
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
        public double Health, Shield, Energy, Damage, DmgStat = double.NaN, ShieldPrev = double.NaN, HpPrev = double.NaN; public bool HaveStats;
        public bool Dead, UnHitable, Dummy;
        public int RecRage = -1, LastMountTick = -1000; public double HealStat = double.NaN;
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
        // IKitWorld
        public bool TryCharacter(EntityId id, out KitCharacterInfo info)
        {
            Char c; info = default(KitCharacterInfo); if (!Chars.TryGetValue(id, out c)) return false;
            info = new KitCharacterInfo { Id = id, TypeId = c.E.TypeId, Team = c.Team, Health = (float)c.Health, MaxHealth = (float)F(c.E, "MaxHealth", 0), MaxRecoveryHealth = (float)F(c.E, "MaxRecoveryHealth", 0), Shield = (float)c.Shield, Energy = (float)c.Energy, IsDead = c.Dead };
            return true;
        }
        public IEnumerable<KitObject> Objects(EntityId owner, EntityId target, int typeId) { return Enumerable.Empty<KitObject>(); }
        public bool TryObject(EntityId id, out KitObject obj) { obj = null; return false; }
        public bool IsCountering(EntityId target, EntityId attacker, int sourceType)
        {
            foreach (var b in BuffsOn(target)) { RetailType bt; if (Cat.TryGet(b.TypeId, out bt) && IsCounterType(bt)) return true; }
            return false;
        }
    }
    sealed class Live
    {
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Projectile P; public EntityId Owner;
        public HashSet<EntityId> MeleeSeen; public bool Grabbed; public int ContactPredTick = -1; public int PierceSeen;
        public Vector2 DashFrom, DashTo; public bool HasDash;
    }

    static int Run(string[] args, string root)
    {
        var replays = V409; GateEvidence.ParseArgs(args);
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        Debug = args.Contains("--debug"); if (Debug) RuhKaanKit.Log = s => Out.WriteLine("LOG " + Rec + " " + s);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--trace") { var tp = args[i + 1].Split(':', '-'); TraceRec = tp[0] + "-" + tp[1]; TraceFrom = int.Parse(tp[2]); TraceTo = int.Parse(tp[3]); }
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--replays-dir" || args[i - 1] == "--variant" || args[i - 1] == "--trace" || args[i - 1] == "--names"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Ruh Kaan kit gate.json");

        // v409 schema (decode) + v410 catalog constants (gameplay identical)
        string data409 = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
        if (!File.Exists(Path.Combine(data409, "NetworkStructure.bin"))) data409 = Path.Combine(root, @"Old\409");
        NetworkSchema schema = null;
        for (int attempt = 0; schema == null; attempt++)
        {
            try { schema = NetworkSchema.LoadClient(data409, new NetworkSchemaOptions { GameplayVersion = 409 }); }
            catch (IOException ex) { if (attempt > 40) throw; Out.WriteLine("v409 schema busy (" + ex.Message.Split('\n')[0].Trim() + "), retrying"); System.Threading.Thread.Sleep(2000); }
        }
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--names") { foreach (var x in args[i + 1].Split(',')) { RetailType nt; Out.WriteLine(x + " = " + (cat.TryGet(int.Parse(x), out nt) ? nt.Name + " " + nt.Path + " bases " + string.Join(">", nt.Ancestors.Skip(1).Take(4).Select(b => b.Name)) : "?")); } return 0; }
        RuhKaanKit.Install(cat);
        var D = RuhKaanKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(RuhKaanData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var replayInfo = new List<object>();
        var dirs = GateEvidence.BaseDirs(root);
        if (args.Contains("--discover"))
        {
            // every v409 recording whose first 2,000 ticks spawn a Harbinger
            foreach (var dir in dirs)
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.GetFiles(dir, "*.clientreplay").OrderBy(x => x))
                {
                    try
                    {
                        if (ReplayReader.ReadHeader(file).GameplayVersion != 409) continue;
                        bool found = false; int n = 0;
                        foreach (var t in new ReplayWorld(file, schema).Ticks()) { if (t.Spawned.Any(e => e.TypeName == Champion)) { found = true; break; } if (++n > 2000) break; }
                        if (found) Out.WriteLine("GLUTTON " + Path.GetFileName(file) + " in " + dir);
                    }
                    catch (Exception ex) { Out.WriteLine("error " + Path.GetFileName(file) + " " + ex.GetBaseException().Message); }
                }
            }
            return 0;
        }

        var baseFiles = new List<string>();
        foreach (var rn in replays)
        {
            string file = null;
            foreach (var dir in dirs) { if (!Directory.Exists(dir)) continue; file = Directory.GetFiles(dir, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn)); if (file != null) break; }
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
            try { map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12"); map.SetCollision(MapGeometry.SpawnBlock, false); } catch (Exception ex) { Out.WriteLine(rn + ": map " + hdr.Map + " not loaded (" + ex.GetBaseException().Message + ")"); }
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, fschema).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            DamageSynced.Clear();
            foreach (var t in new ReplayWorld(file, fschema).Ticks())
                foreach (var e in t.Updated) if (e.TypeName == Champion && F(e, "Damage", 0) > 0) DamageSynced.Add(Id(e));
            var w = new ReplayWorld(file, fschema);
            var chars = new Dictionary<EntityId, Char>(); var rook = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();   // object -> Ruh Kaan champion
            var anyOwner = new Dictionary<EntityId, EntityId>(); // any object -> its champion
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            int ticks = 0, objects = 0;
            var releases = new Dictionary<string, int>(); var lastCount = new Dictionary<EntityId, int>();
            foreach (var t in w.Ticks())
            {
                ticks++;
                ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                foreach (var e in t.Spawned)
                    if (e.Has("Health") && e.Has("MaxHealth"))
                    {
                        RetailState rs; RetailType ct; cat.TryGet(e.TypeId, out ct);
                        var c = new Char { E = e, Id = Id(e), Dummy = e.TypeName == "ArenaDummy", Radius = ct != null && ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                        if (e.TypeName == Champion) rook.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner"); if (o == null) continue;
                    EntityId ch; anyOwner[Id(e)] = chars.ContainsKey(o.Value) ? o.Value : anyOwner.TryGetValue(o.Value, out ch) ? ch : o.Value;
                }
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                if (rook.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !rook.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { if (it == null) continue; var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                foreach (var f in rook) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue) ctx.Aim[f] = fc.Aim.Value; }
                // (MountBuff round marker kept for diagnostics)
                foreach (var e in t.Spawned)
                    if (e.TypeName == "MountBuff") { var tg = Ref(e, "Target"); Char bc; if (tg.HasValue && rook.Contains(tg.Value)) { if (chars.TryGetValue(tg.Value, out bc)) bc.LastMountTick = t.Number; } }
                // releases (AbilityCastCount steps attributed to CastingAbilityType)
                foreach (var b in rook)
                {
                    Char bc; if (!chars.TryGetValue(b, out bc) || (!t.Updated.Contains(bc.E) && !t.Spawned.Contains(bc.E))) continue;
                    int n = (int)F(bc.E, "AbilityCastCount", -1), prev; bool had = lastCount.TryGetValue(b, out prev); lastCount[b] = n;
                    if (had && n > prev) { string an = Name(cat, TypeRef(bc.E, "CastingAbilityType")); int k; releases.TryGetValue(an, out k); releases[an] = k + (n - prev); }
                }

                // --- observations this tick
                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    if (o == null) continue;
                    EntityId champ;
                    if (rook.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (kitTypes.Contains(e.TypeId)) Count("fields " + e.TypeName + " [" + string.Join(",", e.Schema.Fields.Where((x, i) => e.Seen[i]).Select(x => x.Name)) + "]");
                    Count("spawn " + e.TypeName + " ability " + Name(cat, TypeRef(e, "AbilityType")) + (Ref(e, "Target") == champ ? " on self" : Ref(e, "Target") != null ? " on other" : ""));
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                foreach (var e in t.Updated) { Live lu; if (live.TryGetValue(e, out lu) && lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e); }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // diagnostics: age of the live cast object of the same ability when its recorded effect buff spawns
                foreach (var e in spawnedBuffs)
                {
                    int ab = TypeRef(e, "AbilityType"); if (ab == 0) continue;
                    foreach (var l in live.Values)
                        if (l.O != null && l.O.AbilityType == ab && l.E != e && owned.ContainsKey(Id(e)) && owned[Id(e)] == l.Owner)
                        {
                            RemovedEntity rr; string end = removedBy.TryGetValue(l.E, out rr) ? " (removal tick " + string.Join("/", rr.Record.Fields.Select(x => x.Name ?? x.Hash.ToString())) + ")" : "";
                            Measure(l.Type + " -> " + e.TypeName + (Ref(e, "Target") == l.Owner ? " (self)" : "") + " recorded at age (ms)", t.Ms - l.O.SpawnMillis);
                            if (end.Length > 0) Count(l.Type + " -> " + e.TypeName + " on its removal tick" + end);
                        }
                }
                // 1. OnTick for objects live before this tick
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                // 2. new objects: OnSpawn + OnTick
                foreach (var e in spawnedOwned)
                {
                    RetailType type; if (!cat.TryGet(e.TypeId, out type)) continue;
                    var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (ProjectileDef.IsProjectileFamily(type) && kitTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live);
                    if (s == null || !kitTypes.Contains(e.TypeId)) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    Char oc; chars.TryGetValue(champ, out oc);
                    if (ko.Team == 0 && oc != null) ko.Team = oc.Team;
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++; LastCauseType[ko.Id] = type;
                    if (type.Is(DisplacementDef.DashId) && oc != null && oc.HasPos)
                    {
                        var tp = Vec(e, "TargetPosition");
                        if (tp.HasValue) { l.DashFrom = oc.Pos; l.DashTo = tp.Value; l.HasDash = true; var dv = tp.Value - oc.Pos; if (V2.Len(dv) > 1e-3f && V2.Len(ko.State.Vec("Direction")) < 1e-3f) ko.State["Direction"] = V2.Norm(dv); }
                    }
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts
                foreach (var l in live.Values.ToList())
                {
                    if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                    if (l.O != null && l.P != null && l.P.Def.Piercing)
                        while (l.PierceSeen < l.P.PierceHits.Count)
                        {
                            var ptid = l.P.PierceHits[l.PierceSeen++]; var pview = ctx.Views.FirstOrDefault(v => v.Id == ptid);
                            if (pview.Id == ptid) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, pview, l.P.Position); }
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
                            if (view.Team != l.O.Team && Negated(ctx, l, view.Id)) continue;
                            ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
                        }
                    }
                    // host dash contact predictor (scored against the recorded grab)
                    if (l.O != null && l.HasDash && !l.Grabbed && l.ContactPredTick < 0 && t.Ms > l.O.SpawnMillis)
                    {
                        Char oc; if (chars.TryGetValue(l.Owner, out oc) && oc.HasPrev && (t.Ms - l.O.SpawnMillis) / 1000f <= l.O.State.Float("Duration", l.O.Type.Single("Duration")) + 0.05f)
                        { int ci = ContactPrevStep ? Contact(l, oc.PrevPos, oc.Pos, ctx.Views) : Contact(l, oc.Pos, CurrentPos(oc), ctx.Views); if (ci >= 0) l.ContactPredTick = t.Number; }
                    }
                }
                // recorded grabs / dash hits (host events)
                foreach (var e in spawnedBuffs)
                {
                    var tg = Ref(e, "Target"); int ab = TypeRef(e, "AbilityType"); if (tg == null) continue;
                    foreach (var l in live.Values.ToList())
                    {
                        if (l.O == null || !l.HasDash || l.O.AbilityType != ab || l.E == e) continue;
                        bool grabType = !l.Grabbed;   // first recorded dash hit: scores the host contact predictor
                        var view = ctx.Views.FirstOrDefault(v => v.Id == tg.Value); if (view.Id != tg.Value || view.Team == l.O.Team) continue;
                        if (grabType)
                        {
                            l.Grabbed = true;
                            Check(l.Type, "contact:tick", l.ContactPredTick == t.Number, "t" + t.Number + " recorded grab of " + tg + " predicted contact " + (l.ContactPredTick < 0 ? "none" : "t" + l.ContactPredTick));
                            if (l.ContactPredTick >= 0) Measure(l.Type + " contact predicted - recorded (ticks)", l.ContactPredTick - t.Number);
                        }
                        ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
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
                    else if (rem.Fields.Any(f => f.Hash == GuideContact))
                    {
                        // Shadow Bolt hit removal (payload -613507725) names no Target: the component's own hit decides (scored); the recorded
                        // hit effect of that ability on the tick (its Knockback / EffectEventSpell target) is the fallback host event
                        var pr = l.P.Removal;
                        bool comp = pr != null && pr.Kind == RemovalKind.Hit && Math.Abs(pr.Millis - t.Ms) <= 70;
                        EntityId? recT = null;
                        foreach (var e in spawnedBuffs) { if (TypeRef(e, "AbilityType") == l.O.AbilityType && e.TypeName == "Knockback") { recT = Ref(e, "Target"); break; } }
                        if (recT == null) foreach (var e in spawnedOwned) { if (e.TypeName != "EffectEventSpell") continue; var tg = Ref(e, "Target"); Char tc; if (tg.HasValue && chars.TryGetValue(tg.Value, out tc) && tc.Team != l.O.Team) { recT = tg; break; } }
                        Check(l.Type, "flight:untargetedRemovalIsComponentHit", comp && (recT == null || recT.Value == pr.Target), "t" + t.Number + " predicted " + (pr == null ? "none" : pr.ToString()) + " recorded hit effect on " + recT);
                        var hitT = comp ? pr.Target : recT ?? default(EntityId);
                        if (!comp && recT != null) T.Add("(host) untargeted removal resolved from the recorded hit effect|" + l.Type, true);
                        var view = ctx.Views.FirstOrDefault(v => v.Id == hitT);
                        if (!hitT.IsNone && view.Id == hitT) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                    }
                }
                CounterTriggers(ctx, t, live, anyOwner, chars);
                // 4. post-move: OnMoved, then removals (post-move owner pose)
                ctx.PostMove = true;
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                LandingResearch(ctx, t, live, chars, spawnedOwned, spawnedBuffs, removedBy, owned);
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    Count("payload " + l.Type + ": [" + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString()).OrderBy(x => x)) + "]");
                    if (l.O != null)
                    {
                        string why = rem.Fields.Any(f => f.Hash == WallPayload || (f.Hash == DashStopPayload && l.O.Type.Is(DisplacementDef.DashId))) ? "Wall" : rem.Fields.Any(f => f.Name == "Interrupted") ? "Interrupted" : rem.Fields.Any(f => f.Hash == ReplacedPayload) ? "Replaced"
                            : rem.Fields.Any(f => f.Name == "LastTick") ? "LastTick" : rem.Fields.Any(f => f.Name == "Duration") ? "Duration" : rem.Fields.Count == 0 ? "Expired" : "Other";
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                if (TraceRec == rn && t.Number >= TraceFrom && t.Number <= TraceTo) Trace(ctx, t, rook, chars, spawnedOwned, removedBy, owned, cat);
                Compare(ctx, t, rook, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
                // 6. mirrors
                foreach (var r in t.Removed)
                {
                    if (r.Final == null) continue; KitBuffView bv;
                    if (buffEnt.TryGetValue(r.Final, out bv)) { buffEnt.Remove(r.Final); List<KitBuffView> lst; if (buffs.TryGetValue(bv.Target, out lst)) lst.RemoveAll(x => x.Id == bv.Id); }
                }
                foreach (var e in t.Spawned)
                {
                    var tg = Ref(e, "Target"); if (tg == null || !e.Has("Duration")) continue;
                    var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0), Stacks = 1 };
                    buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                }
                Advance(chars, t);
            }
            Out.WriteLine(rn + ": Harbinger " + string.Join(",", rook) + " ticks " + ticks + " scripted objects " + objects + " releases " + releases.Values.Sum());
            foreach (var kv in releases) { int k; TotalReleases.TryGetValue(kv.Key, out k); TotalReleases[kv.Key] = k + kv.Value; }
            if (rook.Count > 0) GateEvidence.Used(file, GateEvidence.Version);
            if (rook.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "folder", Path.GetDirectoryName(file) }, { "harbinger", rook.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "releases", releases }, { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => Name(cat, x)).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }
    static readonly HashSet<EntityId> DamageSynced = new HashSet<EntityId>();
    static readonly SortedDictionary<string, int> TotalReleases = new SortedDictionary<string, int>(StringComparer.Ordinal);

    /// <summary>Host events for live ConsumeBuffs (DirectionalShield + DirectHitCounter): an enemy melee hit list that names the holder, or an
    /// enemy projectile removed with Target = holder, is reported as OnNegated(attacker) on that tick.</summary>
    static void CounterTriggers(Ctx ctx, ReplayTick t, Dictionary<EntityState, Live> live, Dictionary<EntityId, EntityId> anyOwner, Dictionary<EntityId, Char> chars)
    {
        foreach (var l in live.Values.ToList())
        {
            if (l.O == null || !(l.S is ConsumeScript)) continue;
            var holder = l.O.Target.IsNone ? l.O.Owner : l.O.Target;
            var events = new List<KeyValuePair<EntityState, KitHitInfo>>();
            foreach (var e in t.Spawned.Concat(t.Updated))
            {
                RetailType rt; if (!ctx.Cat.TryGet(e.TypeId, out rt) || !MeleeDef.IsMelee(rt) || !Hits(e).Contains(holder)) continue;
                var seen = l.O.Get<HashSet<EntityState>>("gateMelee", null); if (seen == null) l.O.Scratch["gateMelee"] = seen = new HashSet<EntityState>();
                if (!seen.Add(e)) continue;
                events.Add(new KeyValuePair<EntityState, KitHitInfo>(e, new KitHitInfo { SourceObject = Id(e), SourceType = e.TypeId, IsMelee = true }));
            }
            foreach (var r in t.Removed)
            {
                if (r.Final == null) continue; RetailType rt; if (!ctx.Cat.TryGet(r.Final.TypeId, out rt) || !rt.Is("Projectile")) continue;
                var tf = r.Record.Fields.FirstOrDefault(x => x.Name == "Target"); if (tf == null || ParseId(tf.Value.ToString()) != holder) continue;
                events.Add(new KeyValuePair<EntityState, KitHitInfo>(r.Final, new KitHitInfo { SourceObject = Id(r.Final), SourceType = r.Final.TypeId, IsProjectile = true }));
            }
            foreach (var ev in events)
            {
                EntityId a; if (!anyOwner.TryGetValue(Id(ev.Key), out a) || a == l.O.Owner) continue;
                Char ac; if (!chars.TryGetValue(a, out ac) || ac.Team == l.O.Team) continue;
                var view = ctx.Views.FirstOrDefault(v => v.Id == a); if (view.Id != a) continue;
                var hi = ev.Value; hi.Source = a; hi.At = view.Position;
                Count("Consume negation source " + ev.Key.TypeName);
                var found = l.O.Get<HashSet<EntityId>>("gateFound", null); if (found == null) l.O.Scratch["gateFound"] = found = new HashSet<EntityId>();
                found.Add(a);
                if (!ConsumeSeedFromEffect) { ctx.Effects.Add(Marker(l)); l.S.OnNegated(ctx, l.O, view, hi); }
            }
            // recorded negation: a Ruh Kaan-owned EffectEventSpell on an enemy character while ConsumeBuff lives (pairs with one on Ruh Kaan)
            foreach (var e in t.Spawned)
            {
                if (e.TypeName != "EffectEventSpell") continue;
                EntityId ow; if (!anyOwner.TryGetValue(Id(e), out ow) || ow != l.O.Owner) continue;
                var tg = Ref(e, "Target"); Char tc; if (tg == null || !chars.TryGetValue(tg.Value, out tc) || tc.Team == l.O.Team) continue;
                var found = l.O.Get<HashSet<EntityId>>("gateFound", null);
                var rec = l.O.Get<HashSet<int>>("gateRec", null); if (rec == null) l.O.Scratch["gateRec"] = rec = new HashSet<int>();
                if (!rec.Add(t.Number * 1000 + tg.Value.Index % 1000)) continue;
                Check("ConsumeBuff", "negation:hitFinderFound", found != null && found.Contains(tg.Value), "t" + t.Number + " recorded negation effect on " + tg + " (" + tc.E.TypeName + "); finder found " + (found == null ? "none" : string.Join(",", found)));
                var view = ctx.Views.FirstOrDefault(v => v.Id == tg.Value); if (view.Id != tg.Value) continue;
                if (ConsumeSeedFromEffect) { ctx.Effects.Add(Marker(l)); l.S.OnNegated(ctx, l.O, view, new KitHitInfo { Source = tg.Value, At = view.Position }); }
            }
        }
    }
    /// <summary>Consume negations fed to the script: the recorded negation effect (EffectEventSpell pair) (true) or the gate's hit finder.</summary>
    static bool ConsumeSeedFromEffect = true;

    /// <summary>Leap landings (Sinister Strike, Nether Void): the script's landing tick and targets vs the recorded hit effects (Knockback / Curse of
    /// that ability, Ruh Kaan-owned EffectEventSpell on an enemy) within +-2 ticks; distances from the landing pose are measured.</summary>
    static void LandingResearch(Ctx ctx, ReplayTick t, Dictionary<EntityState, Live> live, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs, Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned)
    {
        foreach (var l in live.Values)
        {
            if (l.O == null || (l.Type != "SinisterStrike" && l.Type != "NetherVoidTravelBuff")) continue;
            var recHits = l.O.Get<Dictionary<EntityId, int>>("gRec", null); if (recHits == null) l.O.Scratch["gRec"] = recHits = new Dictionary<EntityId, int>();
            foreach (var e in spawnedBuffs) if (TypeRef(e, "AbilityType") == l.O.AbilityType && e != l.E) { var tg = Ref(e, "Target"); Char tc; if (tg.HasValue && chars.TryGetValue(tg.Value, out tc) && tc.Team != l.O.Team && !recHits.ContainsKey(tg.Value)) recHits[tg.Value] = t.Number; }
            if (l.Type == "SinisterStrike")
                foreach (var e in spawnedOwned) { if (e.TypeName != "EffectEventSpell") continue; var tg = Ref(e, "Target"); Char tc; if (tg.HasValue && chars.TryGetValue(tg.Value, out tc) && tc.Team != l.O.Team && !recHits.ContainsKey(tg.Value)) recHits[tg.Value] = t.Number; }
            { var ages = l.O.Get<Dictionary<int, int>>("gAges", null); if (ages == null) l.O.Scratch["gAges"] = ages = new Dictionary<int, int>(); ages[t.Number] = t.Ms - l.O.SpawnMillis; }
            if (l.O.Get("landed", false) && !l.O.Scratch.ContainsKey("gLandTick"))
            {
                l.O.Scratch["gLandTick"] = t.Number; Vector2 lp; ctx.TryPosition(l.Owner, out lp); l.O.Scratch["gLandPos"] = lp;
                var poses = new Dictionary<EntityId, Vector2>(); foreach (var c in chars.Values) if (c.Team != l.O.Team && c.HasPos && !c.Dead) { Vector2 q; ctx.TryPosition(c.Id, out q); poses[c.Id] = q; }
                l.O.Scratch["gPoses"] = poses; l.O.Scratch["gAge"] = t.Ms - l.O.SpawnMillis;
                l.O.Scratch["gPred"] = new HashSet<EntityId>(ctx.Effects.Where(x => x.Cause == l.O.Id && (x.Kind == KitEffectKind.Damage || x.Kind == KitEffectKind.ApplyBuff)).Select(x => x.Target));
            }
            if (!removedBy.ContainsKey(l.E) || !l.O.Scratch.ContainsKey("gLandTick")) continue;
            int lt = (int)l.O.Scratch["gLandTick"]; var lpos = (Vector2)l.O.Scratch["gLandPos"]; var ps = (Dictionary<EntityId, Vector2>)l.O.Scratch["gPoses"]; var pred = (HashSet<EntityId>)l.O.Scratch["gPred"];
            var dir = l.O.State.Vec("Direction");
            foreach (var kv in recHits) Measure(l.Type + " recorded hit tick - predicted landing tick", kv.Value - lt);
            if (recHits.Count > 0) { int ft = recHits.Values.Min(); var ages = l.O.Get<Dictionary<int, int>>("gAges", null); int age; if (ages != null && ages.TryGetValue(ft, out age)) Count(l.Type + " landing: synced Duration " + l.O.State.Float("Duration", -1).ToString("0.00") + " recorded at age " + (age / 34.0).ToString("0.0") + " ticks (" + age + " ms)"); }
            var rec = new HashSet<EntityId>(recHits.Keys);
            Check(l.Type, "landing:targets", rec.SetEquals(pred), "t" + lt + " age " + l.O.Scratch["gAge"] + " predicted {" + string.Join(",", pred) + "} recorded {" + string.Join(",", recHits.Select(kv => kv.Key + "@t" + kv.Value)) + "} poses {" + string.Join(" ", ps.Select(kv => kv.Key + ":d" + V2.Dist(kv.Value, lpos).ToString("0.00") + "/a" + RetailGeometry.AngleDeg(dir, kv.Value - lpos).ToString("0") + "/r" + (chars.ContainsKey(kv.Key) ? chars[kv.Key].Radius.ToString("0.0") : "?") + (chars.ContainsKey(kv.Key) && !chars[kv.Key].Visible ? "H" : ""))) + "}");
            foreach (var kv in ps) { bool hit = rec.Contains(kv.Key); if (V2.Dist(kv.Value, lpos) < 4) Measure(l.Type + " landing dist " + (hit ? "hit" : "miss"), V2.Dist(kv.Value, lpos)); }
        }
    }

    // --trace <replay>:<fromTick>-<toTick>: per-tick research timeline (stat deltas, owned spawns/removals, melee hits, predictions).
    static string TraceRec; static int TraceFrom, TraceTo;
    static void Trace(Ctx ctx, ReplayTick t, HashSet<EntityId> rk, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat)
    {
        var sb = new StringBuilder("T" + t.Number + " ms" + t.Ms);
        foreach (var a in rk) { Char c; if (!chars.TryGetValue(a, out c) || !c.HaveStats) continue; double dd = F(c.E, "Damage", c.Damage) - c.Damage, de = F(c.E, "Energy", c.Energy) - c.Energy, dh = F(c.E, "Healing", c.HealStat) - c.HealStat; if (Math.Abs(dd) > 1e-3 || Math.Abs(de) > 1e-3 || Math.Abs(dh) > 1e-3) sb.Append(" [" + a + " dDmg " + dd.ToString("0.##") + " dEn " + de.ToString("0.##") + " dHeal " + dh.ToString("0.##") + " cast " + Name(cat, TypeRef(c.E, "CastingAbilityType")) + "]"); }
        foreach (var c in chars.Values) { if (double.IsNaN(c.HpPrev)) continue; double dh = F(c.E, "Health", c.HpPrev) - c.HpPrev; if (Math.Abs(dh) > 1e-3) sb.Append(" hp" + c.Id + (rk.Contains(c.Id) ? "*" : "") + ":" + c.E.TypeName + "/T" + c.Team + "=" + dh.ToString("0.##") + "(" + c.HpPrev.ToString("0.#") + "/" + F(c.E, "MaxRecoveryHealth", -1).ToString("0.#") + ")"); }
        foreach (var kv in ctx.Buffs) foreach (var b in kv.Value) if (rk.Contains(b.Owner) || rk.Contains(kv.Key)) sb.Append(" ~" + Name(cat, b.TypeId) + "@" + kv.Key);
        foreach (var e in spawnedOwned) sb.Append(" +" + e.TypeName + Id(e) + (Ref(e, "Target") != null ? "->" + Ref(e, "Target") : "") + (e.Has("Duration") ? " d" + F(e, "Duration", 0).ToString("0.###") : ""));
        foreach (var kv in removedBy) { EntityId ch; if (owned.TryGetValue(Id(kv.Key), out ch)) sb.Append(" -" + kv.Key.TypeName + Id(kv.Key) + "(" + string.Join(",", kv.Value.Record.Fields.Select(f => (f.Name ?? f.Hash.ToString()) + (f.Name == "Target" ? "=" + f.Value : ""))) + ")"); }
        foreach (var e in t.Spawned.Concat(t.Updated)) { EntityId ch; if (owned.TryGetValue(Id(e), out ch) && e.Has("TargetsHit")) { var h = Hits(e); if (h.Count > 0) sb.Append(" " + e.TypeName + Id(e) + "hits{" + string.Join(",", h) + "}"); } }
        string cause = "?"; foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } sb.Append(" P:" + cause + ":" + e.Kind + (e.TypeId != 0 ? ":" + Name(cat, e.TypeId) : "") + (e.Amount != 0 ? ":" + e.Amount : "") + "->" + e.Target); }
        foreach (var a in rk) { Char c; if (chars.TryGetValue(a, out c) && c.HasPos) { sb.Append(" pos" + a + "=" + c.Pos.X.ToString("0.00") + "," + c.Pos.Y.ToString("0.00")); foreach (var o in chars.Values) if (o.Team != c.Team && o.HasPos) sb.Append(" d" + o.Id + "=" + V2.Dist(o.Pos, c.Pos).ToString("0.00") + (o.Visible ? "" : "H")); } }
        Out.WriteLine(sb.ToString());
    }

    static float DashRadiusScale = 1f;
    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        if (p[0] == "DashRadiusScale") { DashRadiusScale = float.Parse(p[1], Inv); return; }
        if (p[0] == "ContactPrevStep") { ContactPrevStep = p.Length < 2 || p[1] == "1"; return; }
        var f = typeof(RuhKaanKit.Measured).GetField(p[0]);
        if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Dash body contact predictor: this tick's owner step a->b within Radius (else FakeRadius) * scale + the target's SpellCollisionRadius.</summary>
    static int Contact(Live l, Vector2 a, Vector2 b, IReadOnlyList<CharacterView> chars)
    {
        float r = l.O.Type.Single("Radius", 0); if (r <= 0) r = l.O.Type.Single("FakeRadius", 0); r *= DashRadiusScale;
        int best = -1; float bestT = float.MaxValue;
        var ab = b - a; float L2 = V2.Dot(ab, ab);
        for (int i = 0; i < chars.Count; i++)
        {
            var c = chars[i];
            if (c.Id == l.Owner || c.IsDead || c.IsUnHitable || c.Team == l.O.Team) continue;
            float tt = L2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(c.Position - a, ab) / L2)) : 0;
            if (V2.Dist(a + ab * tt, c.Position) <= r + c.SpellCollisionRadius && tt < bestT) { bestT = tt; best = i; }
        }
        return best;
    }

    /// <summary>Host rule: a direct hit on a countering target (Parry, DivineShield facing, Trance, ...) is negated (no OnHit; counted).</summary>
    static bool Negated(Ctx ctx, Live l, EntityId target)
    {
        if (l.O == null || !ctx.IsCountering(target, l.Owner, l.O.Type.Id)) return false;
        T.Add("(negated by a counter buff: no OnHit)|" + l.Type, true); return true;
    }
    static readonly Dictionary<EntityId, RetailType> LastCauseType = new Dictionary<EntityId, RetailType>();
    static KnockbackSpec SpecFor(Dictionary<EntityState, Live> live, KitEffect ef)
    {
        RetailType src = null;
        foreach (var l in live.Values) if (l.O != null && l.O.Id == ef.Cause) { src = l.O.Type; break; }
        if (src == null) src = LastCauseType.ContainsKey(ef.Cause) ? LastCauseType[ef.Cause] : null;
        if (src == null) return null;
        foreach (var v in KnockbackRules.Variants(src)) if (v.Type != null && v.Type.Id == ef.TypeId && Math.Abs(v.Range - ef.Amount) < 1e-3) return v;
        var b = KnockbackRules.For(src); return b != null && b.Type != null && b.Type.Id == ef.TypeId ? b : null;
    }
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
            var ad = Vec(e, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) c.Aim = V2.Norm(ad.Value); c.DmgStat = F(e, "Damage", c.DmgStat); c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.ShieldPrev = F(e, "Shield", c.ShieldPrev); c.HpPrev = F(e, "Health", c.HpPrev);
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
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) { "SinisterStrike", "NetherVoidTravelBuff", "ConsumeBuff", "ReapingScytheBuff", "ShadowBeastBuff",
        "RecastBuff", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell", "ArenaInventoryManagerBuff" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> rook, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, RuhKaanData D, Dictionary<EntityState, Live> live)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<Char, double> incoming = c => chars.Values.Where(x => x.Team != c.Team && !double.IsNaN(x.DmgStat)).Sum(x => Math.Max(0, F(x.E, "Damage", x.DmgStat) - x.DmgStat));

        foreach (var a in rook)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sh = F(c.E, "Shield", 0), hp = F(c.E, "Health", 0);
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Shield = sh; c.Health = hp; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, dh = hp - c.Health;
            var mine = c.Pending.Concat(effects.Where(kv => kv.Value.Source == a && kv.Value.Kind != KitEffectKind.Shield)).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            Func<EntityId, bool> statTarget = id => { Char x; RetailType xt; return chars.TryGetValue(id, out x) && !x.Dummy && !NoStatTypes.Contains(x.E.TypeName); };
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && statTarget(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && statTarget(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (!DamageSynced.Contains(a) || effects.Any(kv => kv.Value.Source == a && kv.Value.Kind == KitEffectKind.Damage && !statTarget(kv.Value.Target)))
            {
                // Damage stat not sent to this recorder: score each target's Health+Shield drop instead
                foreach (var g in effects.Where(kv => kv.Value.Source == a && kv.Value.Kind == KitEffectKind.Damage && (!DamageSynced.Contains(a) || !statTarget(kv.Value.Target))).GroupBy(kv => kv.Value.Target))
                {
                    Char tc; if (!chars.TryGetValue(g.Key, out tc) || double.IsNaN(tc.HpPrev) || !tc.Visible) { T.Add("(not visible to the recorder)|damage(target health)", true); continue; }
                    double now = F(tc.E, "Health", tc.HpPrev) + Math.Max(0, F(tc.E, "Shield", 0)), before = tc.HpPrev + Math.Max(0, double.IsNaN(tc.ShieldPrev) ? 0 : tc.ShieldPrev);
                    double drop = before - now, want = g.Sum(kv => kv.Value.Amount);
                    if (F(tc.E, "Health", 1) <= 0) want = Math.Min(want, before);
                    var cs = g.Select(kv => kv.Key).Distinct().ToList(); string gk = cs.Count == 1 ? cs[0] : "(mixed)"; Count("damage(target health) target type " + tc.E.TypeName);
                    bool exact = Math.Abs(drop - want) < StatTol;
                    if (exact || drop < want - StatTol) Check(gk, "damage(target health)", exact, "t" + t.Number + " " + g.Key + " drop " + drop.ToString("0.##") + " predicted " + want + " [" + string.Join(", ", g.Select(kv => kv.Key + ":" + kv.Value.Amount + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
                    else Check(gk, "damage(target health, other sources)", true);
                }
            }
            if (DamageSynced.Contains(a) && (pd > 0 || dd > 0.001))
                if (Debug) Out.WriteLine("DBGDMG " + Rec + " t" + t.Number + " " + dk + " dd " + dd.ToString("0.###") + " pd " + pd.ToString("0.###") + " " + string.Join(" ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount.ToString("0.###") + "(" + kv.Value.Note + ")")));
                Check(dk, "damage", Math.Abs(dd - pd) < StatTol, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount + "->" + kv.Value.Target + "/" + TypeNameOf(chars, kv.Value.Target) + "{" + string.Join(" ", ctx.BuffsOn(kv.Value.Target).Select(b => Name(cat, b.TypeId))) + "}" + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? (dd < 0.001 ? "(none predicted, no damage: hit objects not on the wire)" : "(none predicted)") : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe);
            }
            var heals = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal && kv.Value.Target == a).ToList();
            if (heals.Count > 0)
            {
                double want = heals.Sum(kv => kv.Value.Amount); double maxH = F(c.E, "MaxRecoveryHealth", F(c.E, "MaxHealth", 1e9));
                want = Math.Min(want, Math.Max(0, maxH - c.Health));
                double inc = c.E.Has("IncomingDamage") ? 0 : 0; double enemy = incoming(c);
                string hk = heals.Select(kv => kv.Key).Distinct().Count() == 1 ? heals[0].Key : "(mixed)";
                if (enemy < 0.001) Check(hk, "heal", Math.Abs(dh - want) < StatTol, "t" + t.Number + " dHealth " + dh.ToString("0.##") + " predicted +" + want + " (health " + c.Health + "/" + maxH + ")");
                else Check(hk, "heal(under enemy damage)", dh <= want + StatTol, "t" + t.Number + " dHealth " + dh.ToString("0.##") + " predicted +" + want + " enemy damage " + enemy.ToString("0.##"));
            }
            // Healing stat (all heals Ruh Kaan did this tick)
            {
                double hl = F(c.E, "Healing", double.NaN);
                if (!double.IsNaN(hl))
                {
                    if (!double.IsNaN(c.HealStat))
                    {
                        var allHeals = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).ToList();
                        double dhs = hl - c.HealStat, ph = allHeals.Sum(kv => kv.Value.Amount);
                        var hc = allHeals.Select(kv => kv.Key).Distinct().ToList();
                        if (ph > 0 || dhs > 0.001)
                            Check(hc.Count == 0 ? "(none predicted)" : hc.Count == 1 ? hc[0] : "(mixed)", "healing(stat)", Math.Abs(dhs - ph) < StatTol || (dhs < ph && dhs >= 0 && c.Health + dhs >= F(c.E, "MaxRecoveryHealth", 1e9) - 0.11),
                                "t" + t.Number + " dHealing " + dhs.ToString("0.##") + " predicted " + ph + " [" + string.Join(",", allHeals.Select(kv => kv.Key + ":" + kv.Value.Amount + "(" + kv.Value.Note + ")->" + kv.Value.Target)) + "] hp " + c.Health + "/" + F(c.E, "MaxRecoveryHealth", -1));
                    }
                    c.HealStat = hl;
                }
            }
            c.Damage = dmg; c.Energy = en; c.Shield = sh; c.Health = hp;
        }

        // heals on allies (Claw of the Undying): the ally's Health rise
        foreach (var g in effects.Where(x => x.Value.Kind == KitEffectKind.Heal && !rook.Contains(x.Value.Target)).GroupBy(x => x.Value.Target))
        {
            Char tc; if (!chars.TryGetValue(g.Key, out tc) || double.IsNaN(tc.HpPrev)) continue;
            string hk = g.Select(kv => kv.Key).Distinct().Count() == 1 ? g.First().Key : "(mixed)";
            if (!tc.Visible) { T.Add("(not visible to the recorder)|" + hk + " heal", true); continue; }
            double rise = F(tc.E, "Health", tc.HpPrev) - tc.HpPrev, want = g.Sum(kv => kv.Value.Amount);
            double room = Math.Min(F(tc.E, "MaxHealth", 1e9), F(tc.E, "MaxRecoveryHealth", 1e9)) - tc.HpPrev; want = Math.Min(want, Math.Max(0, room));
            double enemy = incoming(tc);
            if (enemy < 0.001) Check(hk, "heal(ally)", Math.Abs(rise - want) < StatTol, "t" + t.Number + " " + g.Key + " Health rise " + rise.ToString("0.##") + " predicted " + want);
            else Check(hk, "heal(ally, under enemy damage)", rise <= want + StatTol, "t" + t.Number + " " + g.Key + " Health rise " + rise.ToString("0.##") + " predicted " + want);
        }

        // shields on any character (War Shout / Hold the Line)
        foreach (var g in effects.Where(x => x.Value.Kind == KitEffectKind.Shield).GroupBy(x => x.Value.Target))
        {
            Char tc; if (!chars.TryGetValue(g.Key, out tc)) continue;
            double before = tc.ShieldPrev, now = F(tc.E, "Shield", before);
            string sk = g.Select(kv => kv.Key).Distinct().Count() == 1 ? g.First().Key : "(mixed)";
            if (double.IsNaN(before) || !tc.Visible) { T.Add("(not visible to the recorder)|" + sk + " shield", true); continue; }
            double grant = g.Sum(kv => kv.Value.Amount), ds = now - before;
            double enemy = incoming(tc);
            bool exact = Math.Abs(ds - grant) < StatTol || Math.Abs(now - grant) < StatTol;   // a new WarShoutShield replaces the live one
            if (enemy < 0.001) Check(sk, "shield", exact, "t" + t.Number + " " + g.Key + " Shield " + before + "->" + now + " predicted +" + grant);
            else Check(sk, "shield(under enemy damage)", exact || (ds < grant + 0.011 && grant - ds <= enemy + 0.011), "t" + t.Number + " " + g.Key + " Shield " + before + "->" + now + " predicted +" + grant + " enemy damage " + enemy.ToString("0.##"));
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
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, DurOk(F(m, "Duration", -1), ef.Duration), "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.ApplyBuff && ef.Amount > 0 && m.Has("SlowFactor")) Check(kv.Key, "slowFactor:" + bname, Math.Abs(F(m, "SlowFactor", -1) - ef.Amount) < 0.006, "t" + t.Number + " recorded " + F(m, "SlowFactor", -1) + " predicted " + ef.Amount);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition"); Char tk;
                if (tp.HasValue && chars.TryGetValue(ef.Target, out tk))
                {
                    var p0 = CurrentPos(tk);
                    double err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount);
                    var spec = SpecFor(live, ef); var inp = Vec(tk.E, "InputDirection") ?? default(Vector2); float ms = (float)F(tk.E, "MovementSpeed", 0);
                    if (spec != null && V2.Len(inp) > 0.5f && KnockbackRules.UseInputInfluence && ef.Note != "inward" && ef.Note != "noInput" && ef.Note != "pull") { var u = V2.Norm(inp); float k = spec.InputOffset(ms, ef.Amount, ef.Duration); err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount + u * k); }
                    Measure(kv.Key + " " + bname + " TargetPosition error (m)", err);
                    Measure(kv.Key + " " + bname + " |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    {
                        var push = tp.Value - p0; float pl = V2.Len(push);
                        if (pl > 0.05f)
                        {
                            Func<Vector2, double> ang = v => V2.Len(v) < 1e-3f ? double.NaN : Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(push / pl, V2.Norm(v))))) * 180 / Math.PI;
                            Measure(kv.Key + " " + bname + " push angle vs predicted dir (deg)", ang(ef.Direction));
                            Char oc2; if (chars.TryGetValue(ef.Source, out oc2)) { Measure(kv.Key + " " + bname + " push angle vs ownerPost->target (deg)", ang(p0 - CurrentPos(oc2))); Measure(kv.Key + " " + bname + " push angle vs ownerPre->target (deg)", ang(p0 - oc2.Pos)); }
                            if (Debug) Out.WriteLine("DBGKB " + Rec + " t" + t.Number + " " + kv.Key + " push " + pl.ToString("0.00") + " angPred " + ang(ef.Direction).ToString("0") + " P0 " + p0 + " pre " + tk.Pos + " TP " + tp.Value + " dir " + ef.Direction + " owner " + (oc2 != null ? CurrentPos(oc2) + " pre " + oc2.Pos : "") + " note " + ef.Note);
                        }
                    }
                    { Char oc3; if (Debug && chars.TryGetValue(ef.Source, out oc3)) Out.WriteLine("DBGKB2 " + Rec + " t" + t.Number + " " + kv.Key + " err " + err.ToString("0.000") + " amt " + ef.Amount + " dir " + ef.Direction + " p0 " + p0 + " tp " + tp.Value + " ownerDistPost " + V2.Dist(CurrentPos(oc3), p0).ToString("0.000") + " ownerDistPre " + V2.Dist(oc3.Pos, tk.Pos).ToString("0.000") + " rec " + V2.Dist(tp.Value, p0).ToString("0.000") + " recDur " + F(m, "Duration", -1).ToString("0.000") + " pred " + ef.Amount.ToString("0.000") + " predDur " + ef.Duration.ToString("0.000") + " TPtoOwner " + V2.Dist(tp.Value, CurrentPos(oc3)).ToString("0.000")); }
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " " + bname + " err " + err.ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || CastObjects.Contains(e.TypeName)) continue;
            if (!cat.Types.Any(x => false) && !KitAbility(cat, TypeRef(e, "AbilityType"))) { T.Add("(foreign owner chain)|recall " + e.TypeName, true); continue; }
            int ab = TypeRef(e, "AbilityType"); string abn = Name(cat, ab);
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn + " dur " + F(e, "Duration", -1));
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            bool rec = removedBy.Keys.Any(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec, "t" + t.Number + " predicted consume of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
        }
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ReduceCooldown)) T.Add("(cooldown, not on the wire)|" + kv.Key + " " + kv.Value.Note, true);
    }

    /// <summary>Damage / Shield / Health stats arrive at 0.1 precision.</summary>
    const double StatTol = 0.101;
    static double DurTol = 0.006;
    /// <summary>Synced Duration is the value floored to 0.01 (0.398 -> 0.39, 0.649 + 0.25 -> 0.89).</summary>
    static bool DurOk(double rec, double pred) { return Math.Abs(rec - pred) < DurTol || Math.Abs(rec - Math.Floor(pred * 100 + 1e-4) / 100) < 0.002; }
    static bool ContactPrevStep = false; static int DbgN;
    /// <summary>Host counter rule for the replay: DirectHitCounter / Trance templates and named negation buffs seen negating Ruh Kaan.s hits.</summary>
    static readonly HashSet<string> CounterNames = new HashSet<string>(StringComparer.Ordinal) { "Parry", "DivineShieldBuff", "ArcaneBarrierBuff", "SkyStrikeCounter" };
    static bool IsCounterType(RetailType t) { return CounterNames.Contains(t.Name) || (t.Is("DirectHitCounter") && !t.Is("DirectionalShield")) || t.Is("Trance"); }
    /// <summary>Targets whose damage does not count in the attacker's Damage stat (scored by their Health drop instead).</summary>
    static readonly HashSet<string> NoStatTypes = new HashSet<string>(StringComparer.Ordinal) { "ArenaDummy" };
    static bool KitAbility(RetailCatalog cat, int id) { RetailType t; return id != 0 && cat.TryGet(id, out t) && t.Path != null && t.Path.StartsWith(RuhKaanData.Folder, StringComparison.Ordinal); }
    static string LeapTP(Dictionary<EntityState, Live> live, EntityId cause) { foreach (var l in live.Values) if (l.O != null && l.O.Id == cause) return l.O.State.Has("TargetPosition") ? l.O.State.Vec("TargetPosition").ToString() + " dir " + (l.O.State.Has("Direction") ? l.O.State.Vec("Direction").ToString() : "") : "-"; return "gone"; }
    static string TypeNameOf(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"DefiledBlade","Strikes","script","melee hit list (Strikes); Damage 8 + EnergyGain 5 per enemy character; on a Curse holder +BonusDamage 2 and Ruh Kaan heals BonusHealing 6 (+Leech Blade HealingPerCurseHit 2); the Curse stays","DefiledBlade;DefiledBladeSecond"},
        new[]{"ChargedDefiledBlade","Strikes","script","Shadow Energy swing (melee hit list): Damage 18 (+Grim Edge 5) + EnergyGain 5, Curse 2.5 s, Silence SilenceDuration 0.3 (Wicked Strike: rite Duration 0.8); Ruh Kaan heals Healing 12 (+Leech Blade 6); on a Curse holder also +BonusDamage 2 / +BonusHealing 6 (+Leech 2)","ChargedDefiledBlade;recall:Silence"},
        new[]{"Curse","Effects","generic","debuff 2.5 s (Duration from data) applied by Charged Defiled Blade, Sinister Strike (Nether Chains), Claw (Cold Embrace), Nether Void; read by the scripts' curse bonuses","recall:Curse"},
        new[]{"ShadowBolt","Projectile","script","flight = Projectile; hit Damage 30 (+Agony 6 on every hit) + EnergyGain 9, knockback 0.8/0.2 along the flight (KnockbackRules); hit removal (payload -613507725) names no Target: the component hit decides; Affliction debuff (no evidence)","ShadowBolt"},
        new[]{"ClawOfTheWicked","Projectile","script","flight = Projectile; hit Damage 12 (+Tenacious Demon Drain 3) + EnergyGain 7, Ruh Kaan heals Healing 12 (+Drain 3), pull to KnockbackMinDist 1.6 of Ruh Kaan (distance |owner-target| - 1.6, cap R - 1.6; Duration 0.4 x (0.5 + 0.5 x d/R), R = 7 x 1.12 with Tenacious Demon); Cold Embrace: Curse + Immobilize 1.2 s on every hit","ClawOfTheWicked;recall:ClawOfTheWickedKnockback;recall:Immobilize"},
        new[]{"ClawOfTheUndying","Projectile","script","EX: ally hit heals Healing 24, Ruh Kaan SelfHeal 8, ally pulled (Min/Max knockback range/duration); no v409 release","ClawOfTheUndying"},
        new[]{"ConsumeBuff","Effects","script","DirectionalShield counter 1.5 s: each negated direct hit -> GradualSlow (Debuff) 1.5 s on the attacker (re-applied per negation); Shadow Fury buff (no evidence)","ConsumeBuff;recall:GradualSlow"},
        new[]{"ReapingScytheBuff","Effects","script","EX channel: Ticks 6 / 1.5 s (TickOnImpact) Damage 7 to enemies within Radius 2, Ruh Kaan heals 7 per hit; no v409 release","ReapingScytheBuff"},
        new[]{"SinisterStrike","Movement","script","TravelBuff; lands on the first tick with age >= synced Duration (post-move): enemies within Radius 2 + SpellCollisionRadius of the landing pose take Damage 12 (+Nether Chains 6 and Curse on every hit) + EnergyGain 6 per character, knockback 0.8/0.2 owner -> target","SinisterStrike;recall:Knockback"},
        new[]{"NetherVoidTravelBuff","Movement","script","TravelBuff leap (PreWait 0.6 + Duration 0.2): landing Radius 1.6 Curse on enemy characters (4 releases, no enemy in range)","NetherVoidTravelBuff"},
        new[]{"FangOfTheFaceless","Strikes","script","Shadow Beast AreaMelee hit list: Damage 20, knockback 1/0.25 along the aim (KnockbackRules), Ruh Kaan heals Healing 16 per hit; Parry negates","FangOfTheFaceless;FangOfTheFacelessSecond"},
        new[]{"ShadowClaw","Projectile","script","Shadow Beast projectile: Damage 20, Ruh Kaan heals 16, pull toward Ruh Kaan (distance |owner-target| - 1.6 capped at Range 4, Duration 0.33 x (0.5 + 0.5 x d/4), input influence)","ShadowClaw"},
    };
    static readonly string[][] RiteTable = {
        new[]{"WickedStrikeUpgrade","script","Charged Defiled Blade Silence lasts Duration 0.8 (replaces SilenceDuration 0.3); its UpgradeWickedStrike buff type never spawns","equipped (2 recordings): 32/32 Silence durations"},
        new[]{"LeechBladeUpgrade","script","Defiled Blade cursed hit +HealingPerCurseHit 2; Charged +HealingPerChargeHit 6 (+2 on a Curse holder)","equipped (3 recordings): heal 26 = 12 + 6 + 6 + 2"},
        new[]{"GrimEdgeUpgrade","script","Charged Defiled Blade +Damage 5","no v409 evidence"},
        new[]{"AgonyUpgrade","script","Shadow Bolt +AgonyBonusDamage 6 on every hit (objects and uncursed champions included)","equipped (3 recordings): 36 = 30 + 6"},
        new[]{"AfflictionUpgrade","script","Shadow Bolt: Amplify (DebuffType) 4 s, DebuffFactor 0.2","no v409 evidence"},
        new[]{"AccumulateDarknessUpgrade","generic","Shadow Bolt charges (cast pipeline); DamageModifier 0.6 not modelled","no v409 evidence"},
        new[]{"NetherChainsUpgrade","script","Sinister Strike: +BonusDamage 6 and Curse (NetherChainsBuffType) on every hit","equipped (4 recordings): 18 = 12 + 6, Curse on the landing tick"},
        new[]{"DemonicHuntUpgrade","generic","Sinister Strike charges (cast pipeline)","equipped, cooldowns not on the wire"},
        new[]{"ShadowFuryUpgrade","script","Consume: ShadowFuryBuff on Ruh Kaan at the first negation (Shadow Bolt charges)","no v409 evidence"},
        new[]{"GorgeUpgrade","generic","Consume cooldown reduction (not on the wire)","equipped, not observable"},
        new[]{"DeathGripUpgrade","generic","Claw cooldown reduction (not on the wire)","equipped, not observable"},
        new[]{"ColdEmbraceUpgrade","script","every Claw of the Wicked hit: Curse (CurseDebuff) + Immobilize (RootDebuff) 1.2 s","equipped (3 recordings): 7/7"},
        new[]{"TenaciousDemonUpgrade","script","Claw of the Wicked: Drain 3 (damage + self heal) and BonusRangeFactor 0.12 on the pull range R (duration fit)","equipped (2 recordings)"},
        new[]{"HungerUpgrade","exception","Shadow Beast Hunger knockback on transform (HungerRadius 5) not modelled","no v409 evidence"},
        new[]{"ShadowProwlUpgrade","generic","Shadow Beast haste (Effects fold)","no v409 evidence"},
        new[]{"ReaperUpgrade","generic","Shadow Energy rate (charged ability progress; not scored)","equipped"},
        new[]{"NightStalkerUpgrade","generic","movement speed (Effects fold)","no v409 evidence"},
        new[]{"NetherBladeUpgrade","generic","Nether Void: Rage 1 (Shadow Energy charge)","no v409 evidence"},
    };
    /// <summary>Measured switches: winner (default) vs the alternative, kit-table rate over the five recordings.</summary>
    static readonly string[][] SwitchAlternatives = {
        new[]{"StrikeLandsAtDuration","true","94.52","84.72 (land on the removal tick)"},
        new[]{"StrikeUsesTypeDuration","false","94.52","92.55 (type Duration 0.3 instead of the synced distance-scaled Duration)"},
        new[]{"StrikeCentreAhead","false","94.52","90.30 (circle centred FakeRadius ahead along Direction)"},
        new[]{"StrikeSlack","0","94.52","92.85 (+0.15 m), 91.95 (+0.3 m), 94.37 (-0.15 m)"},
        new[]{"LandSlackMs","0","94.52","94.08 (10 ms early)"},
        new[]{"AreaAddsBody","true","94.52","93.05 (no target SpellCollisionRadius)"},
        new[]{"NetherChainsAlways","true","94.52","90.34 (bonus only on cursed, no Curse)"},
        new[]{"BladeCurseBonus","true","94.52","93.00"},
        new[]{"BladeConsumesCurse","false","94.52","92.98 (the Curse is never removed by a Defiled Blade hit)"},
        new[]{"ChargedHealsPerHit","true","94.52","94.16"},
        new[]{"ChargedCurseBonus","true","94.52","93.82"},
        new[]{"ChargedSilences","true","94.52","92.86"},
        new[]{"WickedStrikeSilence","true","94.52","93.40 (Silence 0.3 with Wicked Strike)"},
        new[]{"ColdEmbraceAlways","true","94.52","94.12 (root only on cursed)"},
        new[]{"AgonyAlways","true","94.52","94.15 (bonus only on cursed)"},
        new[]{"ClawHealsOwner","true","94.52","94.36 (fewer checks: 1942/2058)"},
        new[]{"PullToMinDist","true","94.52","88.95 (full KnockbackRange)"},
        new[]{"PullDurationScales","true","94.52","91.08 (KnockbackDuration)"},
        new[]{"TenaciousRange","true","94.52","93.54 (R = 7 with Tenacious Demon)"},
        new[]{"ClawCapMinusMinDist","true","94.52","94.33 (cap R)"},
        new[]{"ShadowClawInputInfluence","true","94.52","94.19"},
        new[]{"BeastHealsPerHit","true","94.52","94.42 (fewer checks)"},
        new[]{"AnyOwnersCurse","false","94.52","94.52 (no difference: one Ruh Kaan per team)"},
        new[]{"VoidLandsAtDuration","true","94.52","94.51"},
        new[]{"ScytheHealPerHit","true","94.52","94.52 (no Reaping Scythe release in v409)"},
    };
    static readonly List<string> Findings = new List<string> {
        "Ruh Kaan's retail folder is Characters\\Harbinger (champion type Harbinger 550061327 = roster ledger Ruh Kaan id). No v410 recording has a Harbinger; the five v409 recordings (240403-053732, 250728-062729 installed; 260424-143941, 260428-175134, 260502-144920 in Old\\409\\ClientReplays; 897 releases) decode with dataserver/data/v409 and are scored against the v410 catalog constants (v409 gameplay = v410).",
        "Curse (2.5 s) is the kit's hub: Charged Defiled Blade, Sinister Strike with Nether Chains, Claw with Cold Embrace and Nether Void apply it. A Defiled Blade hit on a Curse holder deals +BonusDamage 2 and heals Ruh Kaan BonusHealing 6 (+Leech Blade 2) without consuming the Curse (141/141 Defiled Blade checks); a Charged Defiled Blade on a Curse holder also adds BonusDamage 2 / BonusHealing 6 (+Leech 2): 20 = 18 + 2, heal 26 = 12 + 6 + 6 + 2.",
        "Wicked Strike replaces the charged Silence duration (0.3) with its Duration 0.8 (32/32); its UpgradeWickedStrike create-object type (1320998197) never spawns.",
        "Sinister Strike lands on the first tick with age >= the synced (distance-scaled) Duration (0.23 -> 238 ms, 0.25-0.26 -> 271 ms, 0.28-0.30 -> 305 ms), post-move. Targets: circle Radius 2 + target SpellCollisionRadius on the landing pose (140/144 landing target sets). Nether Chains adds 6 damage and a Curse on every hit (not only on cursed targets). Knockback 0.8/0.2 owner -> target (TargetPosition <= 0.35 m 46/48).",
        "Claw of the Wicked pulls to KnockbackMinDist of Ruh Kaan: distance = |owner - target| - 1.6, capped at R - 1.6; Duration = KnockbackDuration 0.4 x (DurationFactorRate 0.5 + 0.5 x d / R) floored to 0.01, with R = KnockbackRange 7 x (1 + Tenacious Demon BonusRangeFactor 0.12) when the rite is equipped (70/78 durations). No input influence. The landing point is 1.4-2.2 m from Ruh Kaan's post-move pose (he moves while casting): TargetPosition within 0.35 m on 43/78.",
        "Shadow Claw (beast form) uses the same duration rule (0.33 x (0.5 + 0.5 x d/4)) but keeps the target's input influence (9/11 within 0.35 m).",
        "Shadow Bolt's hit removal carries payload -613507725 with no Target (the 'guide contact' payload of specs/projectile.md): the Projectile component's own hit matches on 26/27. Agony adds 6 on every hit (objects included).",
        "Consume: each negated direct hit puts GradualSlow (ConsumeBuff.Debuff) 1.5 s on the attacker, again on a later negation by the same attacker (29/29 with the recorded negation effect as the event). The negation is visible as a Ruh Kaan-owned EffectEventSpell pair (holder + attacker); enemy melee hit lists do not name Ruh Kaan on a negated swing, so the gate's hit finder (melee lists / projectile Targets) finds only 13/29.",
        "Cold Embrace: every Claw hit applies Curse + Immobilize 1.2 s (7/7), not only on cursed targets.",
        "Scoring: warm-up dummy hits are not on the wire (178 energy rises without a damage rise, '(none predicted, no damage...)'); a few Damage rises on the warm-up have no visible object either.",
        "No evidence (0 releases in v409): Claw of the Undying, Reaping Scythe; Nether Void had 4 releases, none with an enemy in range.",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Host/MatchSim (Consume): report negated direct hits on a DirectionalShield + DirectHitCounter holder (ConsumeBuff) through OnNegated with the attacker, also for melee swings that never list the holder in TargetsHit; the replay shows the negation as an EffectEventSpell pair. Same request as the Bakko/Rook gates.",
        "Movement/KnockbackRules: a pull rule for projectiles with KnockbackMinDist + DurationFactorRate (ClawOfTheWicked, ShadowClaw): distance = |owner - target| - KnockbackMinDist (capped), Duration = KnockbackDuration x (DurationFactorRate + (1 - DurationFactorRate) x d / R), no input influence for Claw of the Wicked; Tenacious Demon's BonusRangeFactor scales R. Today For() resolves these sources as a push along the travel direction (the kit computes the pull itself).",
        "Movement/TravelBuff: a landing event (first tick with age >= synced Duration, post-move) so hosts run TravelBuff landing areas (Sinister Strike Radius 2 + body, Nether Void Radius 1.6) without per-kit timing code.",
        "Components/ProjectileRules: Shadow Bolt hit removals (payload -613507725) name no Target; the host must take the hit target from the Projectile component (as for EntanglingRoots / SpiritGuide).",
        "Rites engine: Wicked Strike (UpgradeType 5) replaces ChargedDefiledBlade.SilenceDuration with the rite Duration 0.8; Nether Chains (UpgradeType 6) adds BonusDamage and NetherChainsBuffType on every Sinister Strike hit; Agony adds AgonyBonusDamage on every Shadow Bolt hit; Cold Embrace applies CurseDebuff + RootDebuff on every Claw hit. A rite-effect table for these would let the kit drop its per-rite branches.",
        "Net/NetworkSchema: data/v409/Gameplay.go.bin was still briefly locked by another process during one run (IOException in SharedFile.Open); the gate retries for 80 s.",
        "KitApi: no change required for this kit.",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(';');
            var keys = T.C.Keys.Where(k => prefixes.Any(p => p.Contains("|") ? k == p : k.StartsWith(p + "|", StringComparison.Ordinal))).ToList();
            GateEvidence.Row(keys);
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = n == 0 ? (row[2] == "script" ? "scripted, no v409 checks" : row[2] + ", no v409 checks") : 100.0 * p2 / n >= 95 ? row[2] == "script" ? "scripted, gated" : row[2] + ", gated" : row[2] == "script" ? "scripted, partial" : row[2] + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(26) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        var listed = new HashSet<string>(KitTable.Select(r => r[0]).Concat(RiteTable.Select(r => r[0])));
        var others = cat.Types.Where(x => x.Path != null && x.Path.StartsWith(RuhKaanData.Folder, StringComparison.Ordinal) && !listed.Contains(x.Name)).OrderBy(x => x.Name)
            .Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "Harbinger" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : "unclassified" },
                { "note", x.Is("Ability") ? "ability row: release timing/energy/cooldown by the Cast library (cast gate)" : "" } }).ToList();
        var rites = RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] }, { "evidence", r.Length > 3 ? r[3] : "" } }).ToList();
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = RuhKaanKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(RuhKaanKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Ruh Kaan kit scripts (dataserver/Kits/RuhKaan; retail folder Characters\\Harbinger, champion type Harbinger 550061327) replay-seeded against the five v409 recordings with a Harbinger (no v410 recording has Ruh Kaan; v409 gameplay = v410). Decoded with the v409 schema (dataserver/data/v409), scored against v410 catalog constants. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; melee hit lists use the recorded TargetsHit; Consume negations use recorded enemy hits on Ruh Kaan; leap landings and channel ticks are found by the scripts from mirrored poses." },
            { "summary", new Dictionary<string, object> { { "byVersion", GateEvidence.Summary() }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "releases", TotalReleases }, { "replays", replays }, { "measuredSwitches", measured }, { "switchAlternatives", SwitchAlternatives.Select(r => (object)new Dictionary<string, object> { { "switch", r[0] }, { "winner", r[1] }, { "kitTableRateWithWinner", r[2] }, { "basis", "kit table before the recall rows joined it (2,153 checks); final table with recall rows: 2,282 checks" }, { "alternative", r[3] } }).ToList() }, { "kitTable", table }, { "riteTable", rites }, { "otherObjects", others }, { "checks", T.Json() }, { "distributions", dist },
            { "removalPayloads", Counts }, { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes; '(cooldown, not on the wire)' counts cooldown reductions (cooldowns are not synced); recall:* rows count recorded Ruh Kaan-owned spawns / consumptions explained by a prediction on the same tick." } };
        Out.WriteLine(GateEvidence.Line());
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        if (outPath != "-") File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"] + " n=" + kv.Value.Count);
        foreach (var kv in Counts) Out.WriteLine("count " + kv.Key + ": " + kv.Value);
        foreach (var kv in T.C.Where(x => x.Key.StartsWith("(") || x.Key.StartsWith("recall"))) Out.WriteLine("row " + kv.Key + " " + kv.Value[1] + "/" + kv.Value[0]);
        if (Debug) foreach (var kv in Fails) { Out.WriteLine("FAIL " + kv.Key); foreach (var s in kv.Value) Out.WriteLine("   " + s); }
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
