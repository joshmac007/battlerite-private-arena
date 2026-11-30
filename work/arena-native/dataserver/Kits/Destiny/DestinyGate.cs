// DestinyGate.exe [gameRoot] [out.json|-] [--replays a,b] [--replays-dir <dir>[,<dir>]] [--variant name=value ...] [--data <v409 dir>] [--trace rec:from-to] [--alternatives]
// 2026-11-30: reads every v409 AND v410 recording with the champion (v410 with the retail schema NetworkSchema.Default) plus any
// --replays-dir folder (e.g. a friend's recordings of the same matches: a recording of a match already counted replaces it only when its
// client played this champion, otherwise it is dropped; Kits/Tools/GateEvidence.cs). Report summary.byVersion = v409 / v410 / combined.
// Statements below that say "no v410 recording" predate this; the v410 evidence notes are in the report findings and dataserver/README.md.
// --alternatives re-runs the gate once per measured switch value (child processes) and records the rates in measuredAlternatives.
// Replay-seeded gate for the Destiny kit scripts (Kits/Destiny/DestinyKit.cs; retail folder Characters\MetalWarden, champion type MetalWarden
// 870711570). Destiny has no v410 recording: the gate runs on every v409 recording with a MetalWarden (header GameplayVersion 409 and
// ChampionIds; installed ClientReplays plus Old\409\ClientReplays) decoded with the v409 schema in dataserver/data/v409. v409 and v410 differ
// only in SharedSeason* types (outputs/Data host - v409 round trip.json), so constants come from the v410 RetailCatalog. Evidence is thin
// (one recording, ~180 releases); the isolated drills (outputs/Data host - drills.md) are secondary evidence and listed in the report.
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Destiny-owned object a script drives
// (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved / OnNegated like MatchSim would, and
// compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Destiny vs her Damage stat rise (dummy targets: dummy Health drop)
//   energy   : predicted EnergyGain vs her Energy rise (ticks where Energy fell = EX / ultimate spend are skipped)
//   shield   : predicted Shield grant vs the target's Shield rise
//   buffs    : predicted ApplyBuff (target, type) vs recorded Destiny-owned buff spawns on that target this tick (+ Duration)
//   knockback: predicted Knockback vs recorded spawn (type, Duration exact, TargetPosition within 0.35 m)
//   recall   : recorded Destiny-owned kit buff spawns explained by a prediction on the same tick
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded; landing: Throw component vs recorded removal
// Hit inputs (the host's component events): consumed projectiles = recorded removal Target; throws = Throw.Tick affected list on the landing
// tick; Magnetic Orb / Pinball contacts = the recorded hit effect (Destiny-owned EffectEventSpell on an enemy no projectile/throw explains);
// Plasma Wall line / Plasma Prison contacts = the gate's area finder (segment / circle vs pre-move poses); Sky Strike counter = enemy
// projectile removed on Destiny or enemy melee TargetsHit containing Destiny while the counter lives (OnNegated).
// Report: outputs/Data host - Destiny kit gate.json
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
using DataHost.Kits.Destiny;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class DestinyGate
{
    static TextWriter Out;
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, RangeEndPayload = -1913042087, ProjWallPayload = -6723727, DashStopPayload = 390104445;
    const string Champion = "MetalWarden";
    const int ChampionId = 870711570;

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
    static List<EntityId> List(EntityState e, string name) { var it = e.GetItems(name); var l = new List<EntityId>(); if (it == null) return l; foreach (var x in it) { if (x == null) continue; var id = ParseId(x.ToString()); if (id.HasValue) l.Add(id.Value); } return l; }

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
    static readonly SortedDictionary<string, int[]> Coverage = new SortedDictionary<string, int[]>(StringComparer.Ordinal);   // type -> [spawned, scripted]

    // ------------------------------------------------------------ mirrors
    sealed class Char
    {
        public EntityState E; public EntityId Id; public int Team; public float Radius = 0.5f;
        public Vector2 Pos, PrevPos; public bool HasPos, HasPrev; public Vector2? Aim;
        public int CastingPrev; public double Health = double.NaN, Energy, Damage, Healing, ShieldPrev = double.NaN; public bool HaveStats;
        public bool Dead, UnHitable, Dummy;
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
                if (n != "DivineShieldBuff") return true;
                Char tc, ac; if (!Chars.TryGetValue(target, out tc) || !Chars.TryGetValue(attacker, out ac) || !tc.Aim.HasValue || !tc.HasPos || !ac.HasPos) return true;
                var to = ac.Pos - tc.Pos; if (V2.Len(to) < 1e-3f) return true;
                if (RetailGeometry.AngleDeg(tc.Aim.Value, to) <= 75f) return true;
            }
            return false;
        }
    }
    static readonly HashSet<string> CounterNames = new HashSet<string>(StringComparer.Ordinal) { "Parry", "DivineShieldBuff", "ArcaneBarrierBuff", "SkyStrikeCounter" };
    static bool Negated(Ctx ctx, Live l, EntityId target)
    {
        if (l.O == null || !ctx.IsCountering(target, l.Owner, l.O.Type.Id)) return false;
        T.Add("(negated by a counter buff: no OnHit)|" + l.Type, true); return true;
    }
    sealed class Live
    {
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Projectile P; public Throw Th; public EntityId Owner;
        public HashSet<EntityId> PierceSeen;
    }
    /// <summary>Destiny objects whose character contacts are seeded from the recorded hit effect (EffectEventSpell pair on the target).</summary>
    static readonly HashSet<string> SeededContacts = new HashSet<string>(StringComparer.Ordinal) { "MagneticOrbAlternate", "Pinball", "PinballLast" };
    /// <summary>Area finder slack (m) added to the line / prison radius plus the target SpellCollisionRadius.</summary>
    static float AreaSlack = 0f; static bool AreaUsesTargetRadius = true;
    /// <summary>Removal payload field naming the object that negated / consumed a projectile (counter buff, Mega Sphere).</summary>
    const int NegatedByPayload = -1242974177;
    /// <summary>Counter negation from enemy melee TargetsHit containing Destiny (measured false: the WarAxe hit 2 ticks before a projectile negation).</summary>
    static bool CounterOnMelee = false;
    /// <summary>ChargeupFraction arrives floored to 0.01 on the wire (damage 10 at cf 0.03 = lerp(9, 35, 0.0385)): seed the midpoint cf + 0.005.</summary>
    static bool BoltFractionMidpoint = true;
    static readonly Dictionary<Live, int> recentSeeded = new Dictionary<Live, int>();

    static List<string> FindReplays(string root, string extraDir, string[] filter)
    {
        var main = GateEvidence.BaseFiles(root, false);   // installed + archive copies of rotated-out recordings
        var names = new HashSet<string>(main.Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
        var extra = Directory.Exists(extraDir) ? Directory.GetFiles(extraDir, "*.clientreplay").Where(f => !names.Contains(Path.GetFileName(f))).OrderBy(f => f).ToList() : new List<string>();
        var res = new List<string>();
        foreach (var f in main.Concat(extra))
        {
            if (filter != null && !filter.Any(x => Path.GetFileName(f).Contains(x))) continue;
            ReplayHeaderInfo h; try { h = ReplayReader.ReadHeader(f); } catch { continue; }
            if (h.GameplayVersion != 409 || h.ChampionIds == null || !h.ChampionIds.Contains(ChampionId)) continue;
            res.Add(f);
        }
        return res;
    }

    static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src)) for (int i = 0; ; i++) { try { using (var a = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var b = File.Create(Path.Combine(dst, Path.GetFileName(f)))) a.CopyTo(b); break; } catch (IOException) { if (i > 50) throw; System.Threading.Thread.Sleep(200); } }
        foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    static int Run(string[] args, string root)
    {
        string[] filter = null; string dataDir = null; GateEvidence.ParseArgs(args);
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--replays") filter = args[i + 1].Split(',');
            if (args[i] == "--data") dataDir = args[i + 1];
            if (args[i] == "--trace") { var p = args[i + 1].Split(':'); TraceRec = p[0]; var q = p[1].Split('-'); TraceFrom = int.Parse(q[0]); TraceTo = int.Parse(q[1]); }
        }
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var opts = new HashSet<string> { "--replays", "--variant", "--data", "--trace", "--replays-dir" };
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && opts.Contains(args[i - 1]))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Destiny kit gate.json");
        if (dataDir == null) dataDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
        NetworkSchema schema;
        try { schema = NetworkSchema.LoadClient(dataDir, new NetworkSchemaOptions { GameplayVersion = 409 }); }
        catch (IOException ex)
        {
            // NetworkSchema.LoadNames opens Gameplay.go.bin without read sharing: another gate holding it makes this one fail. Load a private copy.
            Out.WriteLine("v409 data busy (" + ex.Message.Split('\n')[0].Trim() + "); loading a temp copy");
            string tmp = Path.Combine(Path.GetTempPath(), "destinygate-v409-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            CopyDir(dataDir, tmp);
            schema = NetworkSchema.LoadClient(tmp, new NetworkSchemaOptions { GameplayVersion = 409 });
        }
        CharsNow = null;
        DestinyKit.CastingAbility = (c, id) => { Char ch; if (CharsNow == null || !CharsNow.TryGetValue(id, out ch)) return 0; return UsePrevCasting ? ch.CastingPrev : TypeRef(ch.E, "CastingAbilityType"); };

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        DestinyKit.Install(cat);
        var D = DestinyKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(DestinyData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var kitAbilities = new HashSet<int>(cat.Types.Where(t => kitTypes.Contains(t.Id) && t.Is("Ability")).Select(t => t.Id));
        var replayInfo = new List<object>();
        var files = GateEvidence.Find(root, ChampionId, filter, null, FindReplays(root, Path.Combine(root, @"Old\409\ClientReplays"), filter));
        Out.WriteLine("v409+v410 recordings with a MetalWarden: " + files.Count + "; PlasmaPrisonDebuff.BuffType 34 = " + Name(cat, 34));

        foreach (var file in files)
        {
            GateEvidence.Version = GateEvidence.MetaOf(file).Version; var fschema = GateEvidence.Version == 410 ? NetworkSchema.Default : schema;
            var hdr = ReplayReader.ReadHeader(file); Rec = Path.GetFileNameWithoutExtension(file);
            MapGeometry map = null;
            try { map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12"); map.SetCollision(MapGeometry.SpawnBlock, false); } catch (Exception ex) { Out.WriteLine("map " + hdr.Map + ": " + ex.Message); }
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, fschema).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, fschema);
            var chars = new Dictionary<EntityId, Char>(); var dest = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var lastCast = new Dictionary<EntityId, int>();
            var meleeSeenOther = new Dictionary<EntityState, HashSet<EntityId>>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs }; CharsNow = chars;
            int ticks = 0, objects = 0, releases = 0;
            try
            {
                foreach (var t in w.Ticks())
                {
                    ticks++;
                    ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                    foreach (var e in t.Spawned)
                        if (e.Has("Health") && e.Has("MaxHealth"))
                        {
                            RetailState rs; RetailType ct; cat.TryGet(e.TypeId, out ct);
                            var c = new Char { E = e, Id = Id(e), Dummy = e.TypeName == "ArenaDummy", Radius = ct != null && ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                            if (e.TypeName == Champion) dest.Add(c.Id);
                        }
                    foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                    ctx.Views.Clear();
                    foreach (var c in chars.Values)
                        ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                    if (dest.Count == 0) { Advance(chars, t); continue; }
                    foreach (var e in t.Spawned.Concat(t.Updated))
                    {
                        if (e.TypeName == "BattleriteStateSystem")
                        {
                            var o = Ref(e, "Owner"); if (o == null || !dest.Contains(o.Value)) continue;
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
                    foreach (var f in dest) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue) ctx.Aim[f] = fc.Aim.Value; }

                    // --- observations this tick
                    var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                    foreach (var e in t.Spawned)
                    {
                        var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                        if (o == null) continue;
                        EntityId champ;
                        if (dest.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                        owned[Id(e)] = champ; spawnedOwned.Add(e);
                        if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                    }
                    var removedBy = new Dictionary<EntityState, RemovedEntity>();
                    foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                    foreach (var e in t.Updated) { Live lu; if (live.TryGetValue(e, out lu) && lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i] && !(BoltFractionMidpoint && e.Schema.Fields[i].Name == "ChargeupFraction")) Seed(lu.O.State, e.Schema.Fields[i].Name, e); }
                    ctx.Effects.Clear(); ctx.PostMove = false;
                    // 1. OnTick for objects live before this tick
                    foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                    // 2. new objects: OnSpawn + OnTick
                    foreach (var e in spawnedOwned)
                    {
                        RetailType type; if (!cat.TryGet(e.TypeId, out type)) continue;
                        var s = KitRegistry.Get(e.TypeId);
                        if (s != null && !kitTypes.Contains(e.TypeId)) s = null;   // other kits' scripts on shared types are not Destiny's
                        var champ = owned[Id(e)];
                        if (kitTypes.Contains(e.TypeId)) { int[] cv; if (!Coverage.TryGetValue(e.TypeName, out cv)) Coverage[e.TypeName] = cv = new int[2]; cv[0]++; if (s != null) cv[1]++; }
                        Live l = null;
                        if (kitTypes.Contains(e.TypeId) && ProjectileDef.IsProjectileFamily(type))
                        {
                            var st = Vec(e, "StartPosition"); var dir = Vec(e, "Direction"); double range = F(e, "Range", double.NaN);
                            if (st.HasValue && dir.HasValue && !double.IsNaN(range))
                                live[e] = l = new Live { E = e, Type = type.Name, Owner = champ, P = Projectile.FromSynced(ProjectileDef.For(type), Id(e), champ, (int)F(e, "Team", 0), st.Value, dir.Value, (float)range, t.Ms) };
                        }
                        else if (kitTypes.Contains(e.TypeId) && ThrowDef.IsThrow(type))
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
                        if (BoltFractionMidpoint && e.Has("ChargeupFraction")) ko.State["ChargeupFraction"] = (float)Math.Min(1.0, F(e, "ChargeupFraction", 0) + 0.005);
                        if (l == null && !live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                        l.O = ko; l.S = s; objects++; LastCauseType[ko.Id] = type;
                        ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                    }
                    // 3. contacts
                    var struckNow = new HashSet<string>();
                    foreach (var l in live.Values.ToList())
                    {
                        if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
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
                    }
                    foreach (var kv in removedBy)
                    {
                        Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                        var rem = kv.Value.Record;
                        if (l.P != null) ScoreFlight(l, rem, t, chars);
                        if (l.Th != null) { var pr = l.Th.Landing; Check(l.Type, "landing:tick", pr != null && pr.Millis == t.Ms, "t" + t.Number + " recorded removal; predicted landing " + (pr == null ? "none" : (pr.Millis - t.Ms) + " ms off")); }
                        if (l.O == null || l.P == null || l.P.Def.Piercing) continue;
                        var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target");
                        if (tf != null)
                        {
                            var tid = ParseId(tf.Value.ToString()); var view = ctx.Views.FirstOrDefault(v => tid.HasValue && v.Id == tid.Value);
                            if (tid.HasValue && view.Id == tid.Value) { struckNow.Add(l.Owner + ">" + tid.Value); if (view.Team != l.O.Team && Negated(ctx, l, view.Id)) continue; ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                        }
                    }
                    // seeded contacts: Destiny-owned EffectEventSpell on an enemy this tick that no projectile / throw explains -> newest live orb / pinball
                    foreach (var e in spawnedOwned)
                    {
                        if (e.TypeName != "EffectEventSpell") continue;
                        var tg = Ref(e, "Target"); EntityId ch; Char tc;
                        if (tg == null || !owned.TryGetValue(Id(e), out ch) || !chars.TryGetValue(tg.Value, out tc) || tc.Team == chars[ch].Team) continue;
                        if (struckNow.Contains(ch + ">" + tg.Value)) continue;
                        var l = live.Values.Where(x => x.O != null && x.Owner == ch && SeededContacts.Contains(x.Type)).OrderByDescending(x => x.O.SpawnMillis).FirstOrDefault();
                        // the orb discharges on its hit: the hit effect can arrive the tick after the orb's removal
                        if (l == null) l = recentSeeded.Where(x => x.Key.Owner == ch && t.Ms - x.Value <= 2 * 34 + 5).OrderByDescending(x => x.Value).Select(x => x.Key).FirstOrDefault();
                        if (l == null) { Count("hit effect without a live orb/pinball/projectile/throw (" + Name(cat, TypeRef(e, "AbilityType")) + ") t" + t.Number); continue; }
                        struckNow.Add(ch + ">" + tg.Value);
                        var view = ctx.Views.FirstOrDefault(v => v.Id == tg.Value);
                        if (view.Id == tg.Value && !Negated(ctx, l, view.Id)) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position); if (view.IsUnHitable || view.IsDead) Count("seeded contact on an unhitable/dead mirror t" + t.Number); }
                    }
                    // area finder: Plasma Wall line (segment Position01-Position02, Radius) and Plasma Prison (circle) vs pre-move poses
                    foreach (var l in live.Values.ToList())
                    {
                        if (l.O == null || (l.Type != "PlasmaWallLineArea" && l.Type != "PlasmaPrison")) continue;
                        foreach (var c in ctx.Views.ToList())
                        {
                            if (!DestinyData.Enemy(c, l.O.Team) || c.Position.X > 9e3f) continue;
                            float rr = (AreaUsesTargetRadius ? c.SpellCollisionRadius : 0) + AreaSlack;
                            bool inside;
                            if (l.Type == "PlasmaPrison")
                            {
                                var ctr = l.O.State.Vec("Position"); if (V2.Len(ctr) < 1e-3f) ctr = l.O.State.Vec("StartPosition");
                                inside = V2.Dist(c.Position, ctr) <= ThrowDef.For(D.Cat.Find("PlasmaPrisonThrow")).Radius + rr;
                            }
                            else
                            {
                                var a = l.O.State.Vec("Position01"); var b = l.O.State.Vec("Position02");
                                var ab = b - a; float L2 = V2.Dot(ab, ab); float tt = L2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(c.Position - a, ab) / L2)) : 0;
                                inside = V2.Dist(a + ab * tt, c.Position) <= l.O.State.Float("Radius", 0.3f) + rr;
                            }
                            if (inside) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, c, c.Position); }
                        }
                    }
                    // counter negation: enemy projectile removed with Target = Destiny, or new enemy melee TargetsHit containing Destiny
                    foreach (var a in dest)
                    {
                        var counter = live.Values.FirstOrDefault(x => x.O != null && x.Type == "SkyStrikeCounter" && x.Owner == a);
                        if (counter == null) continue;
                        Char me; if (!chars.TryGetValue(a, out me)) continue;
                        foreach (var kv in removedBy)
                        {
                            var e = kv.Key; var nf = kv.Value.Record.Fields.FirstOrDefault(f => f.Hash == NegatedByPayload);
                            if (nf == null || !kv.Value.Record.Fields.Any(f => f.Name == "Negated")) continue;
                            var nid = ParseId(nf.Value.ToString()); if (nid != counter.O.Id) continue;
                            var ow = Ref(e, "Owner"); Char oc; if (ow == null || !chars.TryGetValue(ow.Value, out oc) || oc.Team == me.Team) continue;
                            var av = ctx.Views.FirstOrDefault(v => v.Id == ow.Value);
                            Count("counter: negation event (enemy projectile " + e.TypeName + ")");
                            ctx.Effects.Add(Marker(counter)); counter.S.OnNegated(ctx, counter.O, av, new KitHitInfo { Source = ow.Value, SourceObject = Id(e), SourceType = e.TypeId, IsProjectile = true });
                        }
                        foreach (var e in t.Spawned.Concat(t.Updated))
                        {
                            if (!CounterOnMelee || !e.Has("TargetsHit")) continue; EntityId ch2; if (owned.TryGetValue(Id(e), out ch2)) continue;
                            HashSet<EntityId> seen; if (!meleeSeenOther.TryGetValue(e, out seen)) meleeSeenOther[e] = seen = new HashSet<EntityId>();
                            foreach (var h in List(e, "TargetsHit"))
                            {
                                if (!seen.Add(h) || h != a) continue;
                                var ow = Ref(e, "Owner"); Char oc; if (ow == null || !chars.TryGetValue(ow.Value, out oc) || oc.Team == me.Team) continue;
                                var av = ctx.Views.FirstOrDefault(v => v.Id == ow.Value);
                                Count("counter: negation event (enemy melee " + e.TypeName + ")");
                                ctx.Effects.Add(Marker(counter)); counter.S.OnNegated(ctx, counter.O, av, new KitHitInfo { Source = ow.Value, SourceObject = Id(e), SourceType = e.TypeId, IsMelee = true });
                            }
                        }
                    }
                    // 4. post-move: OnMoved, then removals (post-move owner pose)
                    var removedLive = new List<Live>(); ctx.PostMove = true;
                    foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                    foreach (var kv in removedBy.OrderBy(x => x.Key.TypeName == "MegaSphereProjectile" ? 1 : 0))
                    {
                        Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                        if (l.O != null && SeededContacts.Contains(l.Type)) recentSeeded[l] = t.Ms;
                        if (l.O != null)
                        {
                            var rem = kv.Value.Record;
                            var negBy = rem.Fields.FirstOrDefault(f => f.Hash == NegatedByPayload); EntityId nbo; var nbid = negBy != null ? ParseId(negBy.Value.ToString()) : null;
                            string why = rem.Fields.Any(f => f.Name == "TriggeredExplosion") ? KitRemoveReason.Triggered
                                : rem.Fields.Any(f => f.Name == "Triggered") ? KitRemoveReason.Triggered
                                : rem.Fields.Any(f => f.Name == "Negated") ? ((nbid.HasValue ? owned.TryGetValue(nbid.Value, out nbo) && nbo == l.Owner
                                    : removedBy.Any(x => x.Key.TypeName == "MegaSphereProjectile" && owned.TryGetValue(Id(x.Key), out nbo) && nbo == l.Owner && x.Value.Record.Fields.Any(f => f.Name == "TriggeredExplosion"))) ? KitRemoveReason.Consumed : KitRemoveReason.Blocked)
                                : rem.Fields.Any(f => f.Hash == WallPayload || f.Hash == ProjWallPayload || f.Hash == DashStopPayload) ? KitRemoveReason.Wall : rem.Fields.Any(f => f.Name == "Interrupted") ? KitRemoveReason.Interrupted
                                : rem.Fields.Any(f => f.Hash == ReplacedPayload) ? KitRemoveReason.Replaced : rem.Fields.Any(f => f.Name == "LastTick") ? KitRemoveReason.LastTick
                                : rem.Fields.Any(f => f.Hash == RangeEndPayload) ? KitRemoveReason.RangeEnd : rem.Fields.Any(f => f.Name == "Duration") ? KitRemoveReason.Duration
                                : rem.Fields.Count == 0 ? KitRemoveReason.Expired : KitRemoveReason.Removed;
                            ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                            Count("removal " + l.Type + " " + why);
                        }
                        removedLive.Add(l); live.Remove(kv.Key);
                    }
                    ctx.PostMove = false;
                    // 5. compare
                    if (TraceRec != null && Rec.Contains(TraceRec) && t.Number >= TraceFrom && t.Number <= TraceTo) { TraceLive = live.Values.Concat(removedLive).ToList(); } if (TraceRec != null && Rec.Contains(TraceRec) && t.Number >= TraceFrom && t.Number <= TraceTo) Trace(ctx, t, dest, chars, spawnedOwned, removedBy, owned, cat);
                    Compare(ctx, t, dest, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, kitTypes, kitAbilities);
                    // 6. mirrors
                    foreach (var r in t.Removed)
                    {
                        if (r.Final == null) continue; KitBuffView bv;
                        if (buffEnt.TryGetValue(r.Final, out bv)) { buffEnt.Remove(r.Final); List<KitBuffView> lst; if (buffs.TryGetValue(bv.Target, out lst)) lst.RemoveAll(x => x.Id == bv.Id); }
                    }
                    foreach (var e in t.Spawned)
                    {
                        var tg = Ref(e, "Target"); if (tg == null || !e.Has("Stacks")) continue;
                        var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0), Stacks = Math.Max(1, (int)F(e, "Stacks", 1)) };
                        buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                    }
                    Advance(chars, t);
                }
            }
            catch (Exception ex) { Out.WriteLine(Rec + ": replay aborted: " + ex.GetBaseException().Message + "\n" + ex.GetBaseException().StackTrace); }
            Out.WriteLine(Rec + ": MetalWarden " + string.Join(",", dest) + " ticks " + ticks + " releases " + releases + " scripted objects " + objects);
            if (dest.Count > 0) GateEvidence.Used(file, GateEvidence.Version);
            if (dest.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "set", file.IndexOf(@"Old\409", StringComparison.OrdinalIgnoreCase) >= 0 ? "Old\\409 extra" : "installed" }, { "gameplayVersion", hdr.GameplayVersion }, { "map", hdr.Map }, { "matchType", hdr.MatchType },
                    { "metalWarden", dest.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "releases", releases }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => Name(cat, x)).ToList()) } });
        }
        LoadDrills(repo);
        if (args.Contains("--alternatives")) RunAlternatives(root, (filter != null ? new[] { "--replays", string.Join(",", filter) } : new string[0]).Concat(GateEvidence.ForwardArgs()).ToArray());
        WriteReport(outPath, replayInfo, cat, files.Count);
        return 0;
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        if (p[0] == "UsePrevCasting") { UsePrevCasting = p.Length < 2 || p[1] == "1"; return; }
        if (p[0] == "AreaSlack") { AreaSlack = float.Parse(p[1], Inv); return; }
        if (p[0] == "AreaUsesTargetRadius") { AreaUsesTargetRadius = p[1] == "1"; return; }
        if (p[0] == "CounterOnMelee") { CounterOnMelee = p[1] == "1"; return; }
        if (p[0] == "BoltFractionMidpoint") { BoltFractionMidpoint = p[1] == "1"; return; }
        if (p[0] == "UseInputInfluence") { KnockbackRules.UseInputInfluence = p[1] == "1"; return; }
        var f = typeof(DestinyKit.Measured).GetField(p[0]);
        if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else if (f.FieldType == typeof(int)) f.SetValue(null, int.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    static readonly Dictionary<EntityId, RetailType> LastCauseType = new Dictionary<EntityId, RetailType>();
    static Dictionary<EntityId, Char> CharsNow; static bool UsePrevCasting = true;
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
            var ad = Vec(e, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) c.Aim = V2.Norm(ad.Value);
            c.Health = F(e, "Health", c.Health); c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.ShieldPrev = F(e, "Shield", c.ShieldPrev); c.CastingPrev = TypeRef(e, "CastingAbilityType");
            c.Dead = F(e, "IsDead", 0) != 0 || F(e, "Health", 1) <= 0; c.UnHitable = F(e, "IsUnHitable", 0) != 0;
        }
    }

    static void ScoreFlight(Live l, RemovalRecord rem, ReplayTick t, Dictionary<EntityId, Char> chars)
    {
        var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target"); var tid = tf != null ? ParseId(tf.Value.ToString()) : null;
        bool isChar = tid.HasValue && chars.ContainsKey(tid.Value);
        bool range = rem.Fields.Any(f => f.Hash == RangeEndPayload || f.Name == "LastTargetHit");
        bool wall = rem.Fields.Any(f => f.Hash == ProjWallPayload);
        var pr = l.P.Removal;
        if (l.Type == "MegaSphereProjectile")
        {
            if (rem.Fields.Any(f => f.Name == "TriggeredExplosion")) { Check(l.Type, "flight:triggered(alive until shot)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr); return; }
            if (rem.Fields.Count == 0) { Check(l.Type, "flight:rangeEnd(no payload)", pr != null && pr.Millis == t.Ms && pr.Kind == RemovalKind.RangeEnd, "t" + t.Number + " recorded payload-less end; predicted " + (pr == null ? "none" : pr.ToString() + " (" + (pr.Millis - t.Ms) + " ms)")); return; }
        }
        string kind = isChar && !l.P.Def.Piercing ? "hit" : range ? "rangeEnd" : wall ? "wall" : "other";
        if (kind == "other") { Count("flight other removal " + l.Type + " [" + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString())) + "]"); Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr); return; }
        bool ok;
        if (kind == "hit" && chars[tid.Value].Team == chars.Where(c => c.Key == l.Owner).Select(c => c.Value.Team).FirstOrDefault() && !l.P.Def.PriorityCollision)
        {
            bool self = tid.Value == l.Owner;
            Check(l.Type, self ? "flight:hit(own projectile reflected back, unmodelled)" : "flight:hit(ally; Components has no ally contact)", pr != null && pr.Millis == t.Ms && pr.Kind == RemovalKind.Hit && pr.Target == tid.Value, "t" + t.Number + " recorded " + (self ? "self" : "ally") + " hit " + tid + " predicted " + (pr == null ? "none" : pr.ToString()));
            return;
        }
        if (kind == "hit") ok = pr != null && pr.Millis == t.Ms && pr.Kind == RemovalKind.Hit && pr.Target == tid.Value;
        else if (kind == "rangeEnd") ok = pr != null && pr.Millis == t.Ms && (pr.Kind == RemovalKind.RangeEnd || pr.Kind == RemovalKind.Pierce);
        else ok = pr != null && pr.Millis == t.Ms && pr.Kind == RemovalKind.Wall;
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // --trace <rec>:<from>-<to>: per-tick research timeline (stat deltas, owned spawns/removals, predictions).
    static string TraceRec; static int TraceFrom, TraceTo; static List<Live> TraceLive = new List<Live>();
    static void Trace(Ctx ctx, ReplayTick t, HashSet<EntityId> dest, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat)
    {
        var sb = new StringBuilder("T" + t.Number + " ms" + t.Ms);
        foreach (var a in dest) { Char c; if (!chars.TryGetValue(a, out c)) continue; double dd = F(c.E, "Damage", 0) - c.Damage, de = F(c.E, "Energy", 0) - c.Energy; if (Math.Abs(dd) > 1e-3 || Math.Abs(de) > 1e-3) sb.Append(" [" + a + " dDmg " + dd.ToString("0.##") + " dEn " + de.ToString("0.##") + "]"); var ca = TypeRef(c.E, "CastingAbilityType"); if (ca != 0) sb.Append(" cast:" + Name(cat, ca)); }
        foreach (var c in chars.Values)
        {
            if (double.IsNaN(c.Health)) continue; double dh = F(c.E, "Health", c.Health) - c.Health, ds = F(c.E, "Shield", c.ShieldPrev) - c.ShieldPrev;
            if (Math.Abs(dh) > 1e-3) sb.Append(" hp" + c.Id + (dest.Contains(c.Id) ? "*" : "") + ":" + c.E.TypeName + "/T" + c.Team + "=" + dh.ToString("0.##"));
            if (!double.IsNaN(ds) && Math.Abs(ds) > 1e-3) sb.Append(" sh" + c.Id + "=" + ds.ToString("0.##"));
        }
        foreach (var e in spawnedOwned) sb.Append(" +" + e.TypeName + Id(e) + (Ref(e, "Target") != null ? "->" + Ref(e, "Target") : "") + (e.Has("Duration") ? " d" + F(e, "Duration", 0).ToString("0.###") : "") + (e.Has("ChargeupFraction") ? " cf" + F(e, "ChargeupFraction", 0).ToString("0.###") : "") + (e.Has("TargetPosition") ? " tp" + Vec(e, "TargetPosition") : ""));
        foreach (var kv in removedBy) { EntityId ch; if (owned.TryGetValue(Id(kv.Key), out ch)) sb.Append(" -" + kv.Key.TypeName + Id(kv.Key) + "(" + string.Join(",", kv.Value.Record.Fields.Select(f => (f.Name ?? f.Hash.ToString()) + (f.Name == "Target" ? "=" + f.Value : ""))) + ")"); }
        foreach (var kv in removedBy) { EntityId ch; if (!owned.TryGetValue(Id(kv.Key), out ch)) { var tf = kv.Value.Record.Fields.FirstOrDefault(f => f.Name == "Target"); if (tf != null && dest.Any(a => ParseId(tf.Value.ToString()) == a)) sb.Append(" -enemy " + kv.Key.TypeName + "->Destiny(" + string.Join(",", kv.Value.Record.Fields.Select(f => f.Name ?? f.Hash.ToString())) + ")"); } }
        foreach (var kv in removedBy) { EntityId ch; if (!owned.TryGetValue(Id(kv.Key), out ch) && kv.Value.Record.Fields.Any(f => f.Name == "Negated")) sb.Append(" -NEG " + kv.Key.TypeName + Id(kv.Key) + " own " + Ref(kv.Key, "Owner") + "(" + string.Join(",", kv.Value.Record.Fields.Select(f => (f.Name ?? f.Hash.ToString()) + "=" + f.Value)) + ")"); }
        foreach (var e in t.Spawned) { EntityId ch; if (!owned.TryGetValue(Id(e), out ch) && dest.Any(a => Ref(e, "Target") == a)) sb.Append(" +onDestiny " + e.TypeName + " own " + Ref(e, "Owner")); }
        string cause = "?"; foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } sb.Append(" P:" + cause + ":" + e.Kind + (e.TypeId != 0 ? ":" + Name(cat, e.TypeId) : "") + (e.Amount != 0 ? ":" + e.Amount.ToString("0.##") : "") + "->" + e.Target); }
        foreach (var c in chars.Values) { if (dest.Contains(c.Id)) continue; var ca = TypeRef(c.E, "CastingAbilityType"); if (ca != 0) sb.Append(" C" + c.Id + ":" + Name(cat, ca)); foreach (var b in ctx.BuffsOn(c.Id)) { RetailType bt; if (cat.TryGet(b.TypeId, out bt) && (bt.Is("Channeling") || bt.Name.Contains("Channel") || bt.Name.Contains("Charge"))) sb.Append(" B" + c.Id + ":" + bt.Name); } }
        foreach (var e in spawnedOwned) if (e.TypeName == "EffectEventSpell") sb.Append(" EES own=" + Ref(e, "Owner") + " orig=" + Ref(e, "OriginalOwner") + " ab=" + Name(cat, TypeRef(e, "AbilityType")));
        foreach (var l in TraceLive) if (l.O != null && (l.Type == "MegaSphereProjectile" || l.Type == "MagneticOrbAlternate")) { sb.Append(" LIVE " + l.Type + l.O.Id + " own " + l.Owner); if (l.Type == "MegaSphereProjectile") { var sp = MegaSphereScript.PositionAt(l.O, t.Ms); sb.Append(" pos " + sp.X.ToString("0.00") + "," + sp.Y.ToString("0.00") + " TR " + l.O.State.Float("TargetRange", -1).ToString("0.00") + " R " + l.O.State.Float("Range", -1).ToString("0.00")); foreach (var c in chars.Values) if (c.HasPos && c.Team != chars[l.Owner].Team) sb.Append(" d" + c.Id + "=" + V2.Dist(c.Pos, sp).ToString("0.00")); } }
        foreach (var e in t.Spawned) { if (e.TypeName != "Knockback") continue; var tp = Vec(e, "TargetPosition"); var tg = Ref(e, "Target"); Char tc; if (tp.HasValue && tg.HasValue && chars.TryGetValue(tg.Value, out tc)) sb.Append(" KB->" + tg + " |TP-P|=" + V2.Dist(tp.Value, CurrentPos(tc)).ToString("0.00") + " TP=" + tp.Value.X.ToString("0.00") + "," + tp.Value.Y.ToString("0.00") + " P=" + CurrentPos(tc).X.ToString("0.00") + "," + CurrentPos(tc).Y.ToString("0.00")); }
        Out.WriteLine(sb.ToString());
    }

    // ------------------------------------------------------------ comparison
    static readonly HashSet<string> NotKitSpawns = new HashSet<string>(StringComparer.Ordinal) { "DefensiveMatrixBuffCheck", "DefensiveMatrix", "MagneticOrbAlternate", "MagneticOrbBounce", "SkyStrikeCounter",
        "Pinball", "PinballLast", "RecastBuff", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> dest, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, DestinyData D, HashSet<int> kitTypes, HashSet<int> kitAbilities)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }

        foreach (var a in dest)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0);
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy;
            var mine = c.Pending.Concat(effects.Where(kv => kv.Value.Source == a)).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.Dummy; };
            // training dummies that never take damage (ArenaInvinciDummy, ArenaRangeDummy): the attacker's Damage stat does not rise (v410 training; Ulric gate rule)
            Func<EntityId, bool> invuln = id => { Char x; return chars.TryGetValue(id, out x) && (x.E.TypeName == "ArenaInvinciDummy" || x.E.TypeName == "ArenaRangeDummy"); };
            foreach (var kv in mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && invuln(kv.Value.Target))) T.Add("(invulnerable training dummy)|" + kv.Key + " damage", true);
            mine = mine.Where(kv => !(kv.Value.Kind == KitEffectKind.Damage && invuln(kv.Value.Target))).ToList();
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            foreach (var g in mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target)).GroupBy(kv => kv.Value.Target))
            {
                Char dc = chars[g.Key]; double drop = dc.Health - F(dc.E, "Health", dc.Health); double want = g.Sum(kv => kv.Value.Amount);
                var causes = g.Select(kv => kv.Key).Distinct().ToList(); if (double.IsNaN(drop)) continue;
                Check(causes.Count == 1 ? causes[0] : "(mixed)", "damage(dummy health)", Math.Abs(drop - want) < (causes.Count == 1 && causes[0] == "ChargedBolt" && BoltFractionMidpoint ? 0.11 + 0.13 : 0.11) || (drop > 0 && F(dc.E, "Health", 1) <= 0.01), "t" + t.Number + " dummy drop " + drop + " predicted " + want);
            }
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
            {
                Check(dk, "damage", Math.Abs(dd - pd) < (dk == "ChargedBolt" && BoltFractionMidpoint ? StatTol + 0.13 : StatTol), "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount.ToString("0.##") + "->" + kv.Value.Target + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
                if (dk == "ChargedBolt") Measure("ChargedBolt damage: recorded - predicted", dd - pd);
            }
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? (dd < 0.001 ? "(none predicted, no damage)" : "(none predicted)") : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe);
            }
            c.Damage = dmg; c.Energy = en;
        }
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };
        // shields: target Shield rise vs predicted grant
        foreach (var g in effects.Where(x => x.Value.Kind == KitEffectKind.Shield).GroupBy(x => x.Value.Target))
        {
            Char tc; if (!chars.TryGetValue(g.Key, out tc) || double.IsNaN(tc.ShieldPrev)) continue;
            double ds = F(tc.E, "Shield", tc.ShieldPrev) - tc.ShieldPrev, grant = g.Sum(kv => kv.Value.Amount);
            // host rule: ShieldBlasterBuff holds at most MaxShield (40); a grant tops the current shield up to the cap
            double cap = D.ShieldBlasterBuff.Single("MaxShield"); if (cap > 0) grant = Math.Max(0, Math.Min(grant, cap - tc.ShieldPrev));
            if (!tc.Visible) { T.Add("(not visible to the recorder)|" + g.First().Key + " shield", true); continue; }
            Measure(g.First().Key + " shield: rise - predicted", ds - grant);
            Check(g.First().Key, "shield", Math.Abs(ds - grant) < StatTol, "t" + t.Number + " " + g.Key + " dShield " + ds.ToString("0.##") + " predicted +" + grant + " (before " + tc.ShieldPrev + ")");
        }

        // buffs / knockbacks
        var used = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Source) || !visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            { Char dc; if (chars.TryGetValue(ef.Target, out dc) && F(dc.E, "Health", 1) <= 0) { T.Add("(target killed by the hit)|" + kv.Key + " buff", true); continue; } }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            if (m == null && ef.Kind == KitEffectKind.ApplyBuff && ef.TypeId == D.ShieldBlasterBuff.Id)
            {
                // a live ShieldBlasterBuff on the target is refreshed in place (no new entity): count as an extension
                bool liveShield = ctx.BuffsOn(ef.Target).Any(b => b.TypeId == ef.TypeId);
                if (liveShield) { T.Add(kv.Key + "|buff:ShieldBlasterBuff (live: refreshed, no spawn)", true); continue; }
            }
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (ef.Note != null && ef.Note.StartsWith("Silence (target casting ")) { int ca; int.TryParse(ef.Note.Substring(24).TrimEnd(')'), out ca); T.Add("(research) silence when casting|" + Name(cat, ca), m != null); }
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition"); Char tk;
                if (tp.HasValue && chars.TryGetValue(ef.Target, out tk))
                {
                    var p0 = CurrentPos(tk);
                    double recDist = V2.Dist(tp.Value, p0), err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount), errPlain = err;
                    // host rule (Movement KnockbackRules): the target's input moves TargetPosition (full when the source's KnockbackCanCastAbilities is False)
                    var inp = Vec(tk.E, "InputDirection") ?? default(Vector2); float ms = (float)F(tk.E, "MovementSpeed", 0);
                    RetailType src; LastCauseType.TryGetValue(ef.Cause, out src);
                    if (src != null && KnockbackRules.UseInputInfluence && V2.Len(inp) > 0.5f)
                    {
                        var sp2 = new KnockbackSpec { CanCastAbilities = !src.HasConst("KnockbackCanCastAbilities") || src.Bool("KnockbackCanCastAbilities"), Influence = 1f };
                        float k = sp2.InputOffset(ms, ef.Amount, ef.Duration); err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount + V2.Norm(inp) * k);
                    }
                    Measure(kv.Key + " knockback error without input influence (m)", errPlain);
                    var recDir = V2.Norm(tp.Value - p0);
                    Measure(kv.Key + " " + bname + " TargetPosition error (m)", err);
                    Measure(kv.Key + " knockback |TP-P0| (m)", recDist);
                    if (recDist > 0.05) Measure(kv.Key + " knockback direction error (deg)", Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(recDir, ef.Direction)))) * 180 / Math.PI);
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " " + bname + " err " + err.ToString("0.00") + " |TP-P0| " + recDist.ToString("0.00") + " predicted " + ef.Amount.ToString("0.00") + " dirDot " + V2.Dot(recDir, ef.Direction).ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || NotKitSpawns.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType");
            if (!kitTypes.Contains(e.TypeId) && !kitAbilities.Contains(ab) && e.TypeId != 39) continue;   // not Destiny's kit (equipment, blessings, mounts)
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            string key = "recall:" + e.TypeName + (e.TypeId == 39 || !kitTypes.Contains(e.TypeId) ? " (" + Name(cat, ab) + ")" : "");
            Check(key, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + Name(cat, ab) + " dur " + F(e, "Duration", -1));
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + (e.TypeId == 39 || !kitTypes.Contains(e.TypeId) ? " (" + Name(cat, TypeRef(e, "AbilityType")) + ")" : "") + "|explained", true);
        // spawns (Dispatch orb re-spawn): predicted Spawn vs recorded Destiny-owned spawn of that type this tick (+ Duration)
        var usedSpawn = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Spawn))
        {
            var m = spawnedOwned.FirstOrDefault(e => !usedSpawn.Contains(e) && e.TypeId == kv.Value.TypeId && owned[Id(e)] == kv.Value.Source);
            Check(kv.Key, "spawn:" + Name(cat, kv.Value.TypeId), m != null, "t" + t.Number + " predicted " + Name(cat, kv.Value.TypeId) + " " + kv.Value.Note);
            if (m == null) continue; usedSpawn.Add(m);
            object pd2 = kv.Value.Payload != null ? kv.Value.Payload["Duration"] : null; if (pd2 != null)
            {
                double want = Convert.ToDouble(pd2), got = F(m, "Duration", -1);
                Measure(kv.Key + " spawn Duration: recorded - predicted", got - want);
                Check(kv.Key, "spawnDuration(+-0.04):" + Name(cat, kv.Value.TypeId), Math.Abs(got - want) <= 0.04, "t" + t.Number + " recorded " + got.ToString("0.###") + " predicted " + want.ToString("0.###"));
            }
        }
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ReduceCooldown)) T.Add("(cooldown, not on the wire)|" + kv.Key + " " + kv.Value.Note, true);
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveSelf))
        {
            Live dummy = null; bool rec = removedBy.Keys.Any(e => Id(e) == kv.Value.Cause);
            Check(kv.Key, "removeSelf(recorded removal this tick)", rec, "t" + t.Number + " predicted RemoveSelf " + kv.Value.Note + (dummy == null ? "" : ""));
        }
    }

    const double StatTol = 0.101;
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"Blaster","Projectile","script","flight = Projectile (consumed by the first hit); enemy: Damage 16 + EnergyGain 7 (characters); Charged Bolt cooldown -1 s (not on the wire); shot into the Mega Sphere: hands Damage/EnergyGain to the explosion","Blaster"},
        new[]{"BlasterBoosted","Projectile","script","Plasma Infusion boosted Blaster (Range 10, ally ShieldValue 8) [data only, no v409 spawn]","BlasterBoosted"},
        new[]{"ChargedBolt","Projectile","script","charge-up projectile; Damage lerp(MinDamage 8, MaxDamage 30, ChargeupFraction) (+Power Attachment 1/5 -> 9..35), EnergyGain 10; ChargedBoltSpellBlock 0.25 s, or ChargedBoltSilence lerp(0.4, 0.8) at once on a channeling target","ChargedBolt"},
        new[]{"ChargedBoltSpellBlock","Effects","script","spell-block carrier; removed early without payload (holder cast) -> ChargedBoltSilence with the bolt's charge-scaled duration","ChargedBoltSpellBlock"},
        new[]{"ShieldBlaster","Projectile","script","Defensive Matrix M1 (hits allies): every hit shields Destiny ShieldValue 10; enemy Damage 6; ally ShieldValueAlly 10 (ShieldBlasterBuff, ShieldDuration 4, MaxShield 40)","ShieldBlaster"},
        new[]{"DefensiveMatrix","Effects","script","EX ability-swap buff (cast pipeline); spawn: ShieldBlasterBuff ShieldValue 10 on Destiny","DefensiveMatrix"},
        new[]{"MagneticOrbAlternate","Movement","script","channel orb (discharges on hit); contact (seeded): Damage 14 (+Rebound 6), EnergyGain 4, knockback 5 / 0.4 s along the orb Direction (Rebound: x1.25 range and duration = 6.25 / 0.5; full input influence)","MagneticOrbAlternate"},
        new[]{"MagneticOrbBounce","Movement","script","Dispatch recast TravelBuff; landing at Duration: Radius 1.705 knockback 2.5 / 0.2 from the landing pose, no damage; orb re-spawned with its remaining Duration","MagneticOrbBounce"},
        new[]{"MegaSphereProjectile","Projectile","script","slow projectile with no character contact (kit ProjectileRule); travels to TargetRange and hovers; explosion at range end (removal without payload) or when shot (TriggeredExplosion): enemies within ExplosionRadius 2.75: Damage 14 (+trigger Damage, +trigger EnergyGain each), GradualSlow 1 s, knockback 1.5 m / 0.3 s from the sphere","MegaSphereProjectile"},
        new[]{"SkyStrikeCounter","Effects","script","Trance counter; negation (enemy projectile removal names the counter): EnergyGain 5, SkyStrikeChannelBuff on Destiny, consumed","SkyStrikeCounter"},
        new[]{"SkyStrikeChannelBuff","Movement","script","leap buff (curve); end: Healing Plasma StartValue 12 shield on Destiny (new ShieldBlasterBuff 4 s)","SkyStrikeChannelBuff"},
        new[]{"SkyStrikeAreaSpell","Strikes","script","Throw landing (TimeUntilHit 0.6, Radius 1.7): Damage 22, EnergyGain 5, knockback 2.5 / 0.2 from centre (input influence); Healing Plasma +10 shield per enemy hit","SkyStrikeAreaSpell"},
        new[]{"PlasmaWall","Strikes","generic","Throw (TimeUntilHit 0.2) creating PlasmaWallLineArea (Strikes Throw follow-up)","PlasmaWall"},
        new[]{"PlasmaWallLineArea","Effects","script","line area (Position01-Position02, Radius 0.3); enemy contact from the tick after the spawn: PlasmaWallLeashDebuff (Duration 5, ends with the line)","PlasmaWallLineArea"},
        new[]{"PlasmaWallLeashDebuff","Effects","script","tether; break (removed without payload before the line ends): PlasmaWallSnareDebuff (Sizzle: 0.5 / 2 s) + Sizzle Damage 10","PlasmaWallLeashDebuff"},
        new[]{"PlasmaPrisonThrow","Strikes","generic","EX throw (TimeUntilHit 0.3) creating PlasmaPrison","PlasmaPrisonThrow"},
        new[]{"PlasmaPrison","Effects","script","area; enemy inside from the tick after the spawn: PlasmaPrisonDebuff (Duration 0)","PlasmaPrison"},
        new[]{"PlasmaPrisonDebuff","Effects","script","prison tether; removed with Triggered (escape): Sizzle Damage 10 (Stun 34 / 1.2 s not recorded, off)","PlasmaPrisonDebuff"},
        new[]{"Pinball","Movement","script","ultimate dash with bounces; contact (seeded): DamageList[k] 40/32/24/16/8 over the whole ultimate, FlyingStun 0.6 s, no knockback","Pinball;PinballLast"},
    };
    static readonly string[][] RiteTable = {
        new[]{"PowerAttachmentUpgrade","script","Charged Bolt MinDamage +1 / MaxDamage +5 (10/10 damage ticks with the wire-quantization band)","equipped (v409)"},
        new[]{"DispatchUpgrade","generic+script","Magnetic Orb recast -> MagneticOrbBounce (cast pipeline); landing knockback + orb re-spawn scripted","equipped (v409)"},
        new[]{"ReboundUpgrade","script","Magnetic Orb +BonusDamage 6 (7/7), knockback range and duration x(1 + KnockbackBonus 0.25) (duration 6/6)","equipped (v409)"},
        new[]{"HealingPlasmaUpgrade","script","Sky Strike: StartValue 12 shield when the leap buff ends, +ShieldValue 10 per enemy hit by the area","equipped (v409)"},
        new[]{"SizzleUpgrade","script","Plasma Wall leash break: snare SlowFactor 0.5 for BuffDuration 2 + Damage 10; Plasma Prison escape: Damage 10","equipped (v409)"},
        new[]{"SilencingBlastUpgrade","script","Charged Bolt silence +0.7 s [data only]","equipped v410 training (4 Charged Bolts; dummy buffs not visible: unscored)"},
        new[]{"GlobeTrotterUpgrade","exception","Magnetic Orb haste +0.35 for 1 s (not modelled)","equipped v410 training (no haste object on the wire)"},
        new[]{"PlasmaRainsFromAboveUpgrade","script","Sky Strike +6 damage [data only]","equipped v410 training (one Sky Strike, no area hit: unscored)"},
        new[]{"IOThrottlingUpgrade","script","Sky Strike IOThrottlingDebuff 2.5 s [data only]","drills only"},
        new[]{"PlasmaBoosterUpgrade","exception","Plasma Wall ally haste + shield (not modelled)","equipped v410 training (no ally: unobservable)"},
        new[]{"PlasmaAcceleratorUpgrade","exception","projectiles through Plasma Wall +2 damage / ally speed (not modelled)","drills only"},
        new[]{"LastingPlasmaUpgrade","generic","cooldown / line duration (rite engine; the leash script reads the line's synced Duration)","drills only"},
        new[]{"PlasmaInfusionUpgrade","exception","Blaster through Plasma Prison becomes BlasterBoosted (not modelled)","equipped v410 training, no BlasterBoosted spawn"},
        new[]{"ExpansionPackUpgrade","script","Mega Sphere explosion also applies the rite BuffType for Duration [data only]; NOTE GradualSlow is the sphere's own BuffType and lands without the rite (v409 2/2), so the drill's ExpansionPack failure is the Sim missing the explosion, not the rite","drills only"},
        new[]{"BumperBallUpgrade","script","Pinball +8 damage [data only], +2 bounces (Movement)","drills only"},
        new[]{"TransformerUpgrade","generic","Pinball +2 bounces (Movement)","v410 training: 5 Pinball objects + PinballLast with the rite vs 3 + PinballLast without (consistent)"},
        new[]{"JackpotUpgrade","exception","Pinball debuff (not modelled)","drills only"},
        new[]{"DefenseProtocolUpgrade","script","Defensive Matrix shield 16 (old rite) [data only]","drills only"},
    };
    static readonly List<string> Findings = new List<string> {
        "Destiny's retail folder is Characters\\MetalWarden (champion type MetalWarden 870711570 = ledger Destiny id). No v410 recording has a MetalWarden; exactly one v409 recording does (250728-063437, PRIVATE, 3 MetalWarden entities over three rounds, 180 releases: Blaster 93, Charged Bolt 23, Plasma Wall 15, Shield Blaster 9, Mega Sphere 9, Magnetic Orb 9 + Dispatch bounce 9, Sky Strike 8, Plasma Prison 2, Defensive Matrix 1, Pinball 1). Rites in it: Power Attachment, Dispatch, Rebound, Healing Plasma, Sizzle. Everything else is [data only] or drills only.",
        "Charged Bolt: ChargeupFraction is floored to 0.01 on the wire: damage 10 at cf 0.03, 30.5 at cf 0.82, 9.7 at cf 0.02 all fit lerp(9, 35, cf + 0.0077) (Power Attachment 9..35). The gate seeds cf + 0.005 and accepts a 0.13 quantization band (10/10 damage ticks, 5/5 dummy drops); silence durations confirm it (0.73 at cf 0.82..0.83 = lerp(0.4, 0.8)). EnergyGain 10 on every hit (14/14), not scaled.",
        "Charged Bolt silence: the immediate ChargedBoltSilence goes on targets that are channeling (FireStormHeatWildfireChannel live: 3/3); a target with CastingAbilityType set (BloodAxe) got the SpellBlock carrier instead (so the drill's 'expected SpellBlock' on a dummy is right and the Sim simply drops the carrier). The ChargedBoltSpellBlock carrier (0.25 s, 6/6 durations) removed without payload (holder cast during it) is followed by ChargedBoltSilence with the bolt's charge-scaled duration (0.41 at cf 0.03), 2/2.",
        "Shield Blaster hits allies (ProjectileCollisionFilter 8544) and every hit, ally or enemy, shields Destiny ShieldValue 10; the ally gets ShieldValueAlly 10. All Destiny shields are ShieldBlasterBuff (Duration 4, MaxShield 40): a grant on a live buff refreshes it in place (no new entity) and tops up to 40 (12/12 shield rises with the cap).",
        "Magnetic Orb: the orb discharges (ends) on its hit; contact = Damage 14 + Rebound 6 = 20 (7/7), EnergyGain 4 (7/7). Rebound multiplies both KnockbackRange and KnockbackDuration by 1.25 (Duration 0.5: 6/6). TargetPosition = P0 + (the orb channel's synced Direction) x 6.25 + the target's input offset at full influence (KnockbackCanCastAbilities False): 6/6 within 0.35 m, median error 0.18 m (1.70 m without the input term; the Destiny -> target line gives 3/6).",
        "Dispatch: the MagneticOrbBounce landing (first tick with age >= Duration 0.7) knocks enemies within Radius 1.705 back 2.5 / 0.2 s from the landing pose (with input influence: median error 0.013 m, 5/5) and deals no damage (0 Damage-stat rise on 4 landing ticks; the drills expected none either). It then re-spawns MagneticOrbAlternate on Destiny with the orb's remaining Duration (+0.03 s, one frame: 2/2 within 0.04).",
        "Mega Sphere never collides with characters in flight (the Projectile component predicted hits 3 s early). It travels to its synced TargetRange and hovers until its lifetime Range / Speed (3.455 s) ends, then explodes (removal without payload); a Destiny projectile that reaches it is Negated (Blaster payload names the sphere) and the sphere explodes (TriggeredExplosion). Explosion: enemies within ExplosionRadius 2.75 take Damage 14 plus the trigger's Damage (Blaster 16 -> 30, two dummies 30 + 30) and Destiny gains the trigger's EnergyGain per enemy (7, 14 for two); every target gets GradualSlow (the sphere's own BuffType, BuffDuration 1, without Expansion Pack) and a knockback of 1.50 m / 0.3 s from the sphere (2/2, both explosion kinds; neither KnockbackRange 2 nor KnockbackRangeExplosion 4 fits).",
        "Sky Strike: the counter fires when an enemy projectile is Negated by it (the removal payload field -1242974177 names the counter, 5/5 such events); it grants EnergyGain 5 and spawns SkyStrikeChannelBuff on the same tick, the counter leaves with payload (-436697301, -1335249111). 2 of 7 triggers have no negated projectile on the wire (hidden source). An enemy melee TargetsHit containing Destiny during the counter does not trigger it (WarAxe, 2 events 2 ticks early). Healing Plasma: when SkyStrikeChannelBuff ends Destiny gets a new ShieldBlasterBuff of StartValue 12 (7/7), and the area landing 3 ticks later adds ShieldValue 10 (5/5, one enemy each). Area knockback 2.5 / 0.2 from the centre with input influence (median 0.095 m).",
        "Plasma Wall: the line area tests enemies from the tick after its spawn (6/6 leash spawns on the right tick); PlasmaWallLeashDebuff carries its own Duration 5 (not BuffDuration 1.5) and ends with the line. A leash that breaks (removed without payload while the line lives) applies PlasmaWallSnareDebuff (Sizzle BuffDuration 2) and Sizzle Damage 10 on that tick (5/5); the dummy leashes never broke (no damage). Plasma Prison: PlasmaPrisonDebuff (Duration 0) on enemies inside from the tick after the spawn; removed with the Triggered payload (escape) it deals Sizzle Damage 10 (1/1); no Stun 34 spawn was recorded for that escape.",
        "Pinball: contacts deal DamageList by contact order over the ultimate (40 then 32, 2/2) and FlyingStun 0.6 s (2/2); no Knockback spawn on the targets.",
        "Scoring notes: Blaster / Charged Bolt flights recorded as hitting Destiny herself (4) are reflections by the enemy Vanguard (Bakko) shield; 2 Blaster range ends predicted as hits on dummies; Shield Blaster ally hits fail the flight check because the Projectile component has no ally contact for non-PriorityCollision projectiles (component gap, see change requests).",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Components/Projectile: honour ProjectileCollisionFilter for ally contacts (Shield Blaster 8544 hits allies: 4/4 recorded ally hits predicted as no hit). Today allies are only hit with PriorityCollision.",
        "Components/Projectile: a projectile-vs-projectile contact event (Destiny projectiles reaching her Mega Sphere: Negated + TriggeredExplosion) so the host can call OnRemoved(Consumed) on the projectile, then OnRemoved(Triggered) on the sphere. The kit hands the trigger damage over through DestinyKit.PendingTrigger and needs that order.",
        "Components/Projectile: Mega Sphere ignores map collision in flight (2 flights predicted Wall 2.3 s / earlier than the recorded end) and stops at its synced TargetRange; the kit only removes character contact (SphereRule).",
        "Effects (CastTriggered SpellBlock): the triggered Silence duration comes from the applier (ChargedBolt: lerp(MinSilenceDuration, MaxSilenceDuration, ChargeupFraction)), not a constant; a generic SpellBlock handler would need the carrier to remember it (the kit scripts ChargedBoltSpellBlock today).",
        "Effects: immediate silence on hit for targets holding a Channeling buff (ChargedBolt 3/3; Jade's DisablingShot uses CastingAbilityType, which the Destiny evidence contradicts 0/1) - worth one shared rule.",
        "Net/precision: ChargeupFraction is floored to 0.01 on the wire; hosts that write it should keep the server-side fraction for damage (the gate seeds cf + 0.005).",
    };
    static readonly List<string> Remaining = new List<string> {
        "Mega Sphere explosion knockback distance (1.5 m measured twice) has no data constant behind it; explosion radius vs the target's radius is untested (no miss inside 3.5 m).",
        "2 of 7 Sky Strike triggers have no negated projectile on the wire (melee or hidden source); counter negation of melee is unmodelled (host contract IsCountering covers it).",
        "One Charged Bolt silence (t6911) on a target with no visible channel or cast; one orb contact on a target the mirror flags unhitable (t3260).",
        "Not in the recording ([data only] / drills only): BlasterBoosted / Plasma Infusion, Plasma Accelerator, Plasma Booster, Globe Trotter, IO Throttling, Plasma Rains, Silencing Blast, Expansion Pack, Bumper Ball, Transformer, Jackpot, Lasting Plasma, Defense Protocol; Pinball bounce damage beyond the second contact; Plasma Prison escape Stun 34.",
        "Cooldown effects (Blaster -1 s Charged Bolt cooldown) are not on the wire.",
    };
    static readonly List<string> ChangeRequests = new List<string> {
        "KitApi (additive): a projectile-vs-object contact hook or KitRemoveReason guidance for 'consumed by another of the owner's objects' (Mega Sphere trigger) and an ordering guarantee (consumed projectile's OnRemoved before the triggered object's). HOST-CONTRACT: map removal payload Negated + field -1242974177 naming an own object -> Consumed, naming a counter -> Blocked; TriggeredExplosion / Triggered -> Triggered.",
        "HOST-CONTRACT: counter negation for projectiles = the projectile's removal payload Negated with field -1242974177 naming the counter buff; call OnNegated on that buff (SkyStrikeCounter 5/5).",
        "IKitWorld (additive): IsChanneling(target) / casting state, so the Charged Bolt silence rule does not need the DestinyKit.CastingAbility hook or the buff mirror.",
        "Drills (Data host - drills.json, rerun 19:03 with DataHost.Kits.Destiny.dll loaded): the ChargedBoltSpellBlock failures are gone; ChargedBolt 'damage expected 0, observed 8/9' is a drill expectation gap (ChargedBolt has no Damage constant: lerp(MinDamage, MaxDamage, ChargeupFraction) -> 8 at fraction 0, 9 with Power Attachment). MegaSphere 'expected direct hit at t47' contradicts v409 (no character contact; explosion at lifetime end ~t106 or when shot) - the drill expectation should follow the kit. The BehindWall ChargedBolt hit is the shared Projectile map-pass issue; Dispatch recast rejected 'silenced' is a Cast-pipeline RecastBuff issue; the wire.decode 'unexpected removal payload' failures hit every champion (not this kit).",
        "Sim/SimKits.MapReason: maps Effects 'Expired' to Duration for every buff, so a buff that ends early without payload (Plasma Wall leash break -> snare + Sizzle; ChargedBoltSpellBlock triggered by a cast -> Silence) never reaches the kit as Expired. HOST-CONTRACT already distinguishes Duration (payload Duration=True) from Expired (no payload); MatchSim should pass Expired / Triggered for those ends.",
    };

    // ------------------------------------------------------------ alternatives sweep (--alternatives): one child gate per switch value
    static readonly string[][] Sweep = {
        new[]{"BoltDamageByCharge=0","ChargedBolt"}, new[]{"BoltFractionMidpoint=0","ChargedBolt"}, new[]{"BoltEnergyByCharge=1","ChargedBolt"},
        new[]{"BoltSilencesChanneler=0","ChargedBolt"}, new[]{"BoltSilencesCaster=1","ChargedBolt"}, new[]{"SpellBlockTriggerSilence=0","ChargedBoltSpellBlock"},
        new[]{"ShieldBlasterSelfOnAllyHit=0","ShieldBlaster"}, new[]{"ReboundStretchesDuration=0","MagneticOrbAlternate"}, new[]{"ReboundKnockbackFactor=0","MagneticOrbAlternate"},
        new[]{"OrbPushFromDestiny=1","MagneticOrbAlternate"}, new[]{"UseInputInfluence=0","MagneticOrbAlternate"}, new[]{"OrbEnergy=0","MagneticOrbAlternate"},
        new[]{"BounceDamage=1","MagneticOrbBounce"}, new[]{"BounceRespawnsOrb=0","MagneticOrbBounce"}, new[]{"BounceRespawnExtra=0.033","MagneticOrbBounce"},
        new[]{"SphereExplodesOnly=0","MegaSphereProjectile"}, new[]{"SphereStopsAtTargetRange=0","MegaSphereProjectile"}, new[]{"SphereKnockbackDistance=0","MegaSphereProjectile"},
        new[]{"SphereRadiusAddsTarget=0","MegaSphereProjectile"}, new[]{"CounterOnMelee=1","SkyStrikeCounter"}, new[]{"CounterEnergy=0","SkyStrikeCounter"},
        new[]{"HealingPlasmaShields=0","SkyStrikeChannelBuff"}, new[]{"SkyStrikePushFromCentre=0","SkyStrikeAreaSpell"}, new[]{"LeashBreakSnares=0","PlasmaWallLeashDebuff"},
        new[]{"SizzleOnBreak=0","PlasmaWallLeashDebuff"}, new[]{"AreaUsesTargetRadius=0","PlasmaWallLineArea"}, new[]{"AreaSlack=0.3","PlasmaWallLineArea"},
        new[]{"PrisonEscapeBuff=1","PlasmaPrisonDebuff"}, new[]{"PinballDamageList=0","Pinball"}, new[]{"PinballKnockback=1","Pinball"},
    };
    static void RunAlternatives(string root, string[] passThrough)
    {
        string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
        string tmp = Path.Combine(Path.GetTempPath(), "destinygate-alt-" + System.Diagnostics.Process.GetCurrentProcess().Id);
        Directory.CreateDirectory(tmp);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        var running = new List<KeyValuePair<string[], System.Diagnostics.Process>>();
        var results = new Dictionary<string, object>();
        int idx = 0;
        Func<string[], string> outOf = v => Path.Combine(tmp, v[0].Replace('=', '_').Replace('.', '_') + ".json");
        while (idx < Sweep.Length || running.Count > 0)
        {
            while (idx < Sweep.Length && running.Count < 6)
            {
                var v = Sweep[idx++];
                var psi = new System.Diagnostics.ProcessStartInfo(exe, "\"" + root + "\" \"" + outOf(v) + "\" --variant " + v[0] + " " + string.Join(" ", passThrough)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                var pr = System.Diagnostics.Process.Start(psi); pr.StandardOutput.ReadToEndAsync();
                running.Add(new KeyValuePair<string[], System.Diagnostics.Process>(v, pr));
            }
            var done = running.FirstOrDefault(r => r.Value.HasExited);
            if (done.Value == null) { System.Threading.Thread.Sleep(200); continue; }
            running.Remove(done);
            try
            {
                var rep = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(outOf(done.Key)));
                var sum = (Dictionary<string, object>)rep["summary"];
                object objRate = null, objN = null;
                foreach (var row in (object[])rep["kitTable"]) { var r = (Dictionary<string, object>)row; if ((string)r["object"] == done.Key[1]) { objRate = r["rate"]; objN = r["checks"]; } }
                results[done.Key[0]] = new Dictionary<string, object> { { "object", done.Key[1] }, { "objectRate", objRate }, { "objectChecks", objN }, { "kitTableRate", sum["kitTableRate"] }, { "allAttributedRate", sum["allAttributedRate"] } };
                Out.WriteLine("alt " + done.Key[0] + ": " + done.Key[1] + " " + (objRate ?? "-") + "% (n=" + objN + "), kit table " + sum["kitTableRate"] + "%");
            }
            catch (Exception ex) { results[done.Key[0]] = "failed: " + ex.Message; }
        }
        foreach (var kv in results.OrderBy(k => k.Key)) Alternatives[kv.Key] = kv.Value;
        try { Directory.Delete(tmp, true); } catch { }
    }
    /// <summary>Secondary evidence: the Destiny scenarios of the isolated drills (outputs/Data host - drills.json; Sim without this kit).</summary>
    static void LoadDrills(string repo)
    {
        string f = Path.Combine(repo, "outputs", "Data host - drills.json"); if (!File.Exists(f)) return;
        try
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var d = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(f));
            foreach (var o in (object[])d["scenarios"])
            {
                var s = (Dictionary<string, object>)o; if ((string)s["champion"] != "Destiny") continue;
                var fails = ((object[])s["checks"]).Cast<Dictionary<string, object>>().Where(c => (string)c["status"] == "fail").Select(c => c["check"] + ": expected " + c["expected"] + ", observed " + c["observed"]).ToList();
                DrillEvidence.Add(new Dictionary<string, object> { { "scenario", s["id"] }, { "status", s["status"] }, { "castObject", s["castObject"] }, { "fails", fails } });
            }
        }
        catch (Exception ex) { DrillEvidence.Add("drills.json unreadable: " + ex.Message); }
    }

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat, int files)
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
            int[] cv; Coverage.TryGetValue(row[0], out cv);
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "spawnsInV409", cv != null ? cv[0] : 0 }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(22) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        foreach (var kv in T.C.Where(kv => !KitTable.Any(r => r[4].Split(';').Any(p => kv.Key.StartsWith(p + "|", StringComparison.Ordinal)))))
            Out.WriteLine("  other " + kv.Key + " " + kv.Value[1] + "/" + kv.Value[0]);
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p10", Math.Round(l[(int)(l.Count * 0.1)], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = DestinyKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(DestinyKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Destiny kit scripts (dataserver/Kits/Destiny; retail folder Characters\\MetalWarden, champion type MetalWarden 870711570) replay-seeded against every v409 recording with a MetalWarden (no v410 evidence exists), decoded with the v409 schema (dataserver/data/v409; v409 gameplay = v410). Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; throws the Strikes Throw component; orb / pinball contacts are seeded from the recorded hit effects; Plasma Wall / Prison contacts come from the gate's area finder." },
            { "summary", new Dictionary<string, object> { { "byVersion", GateEvidence.Summary() }, { "recordingsWithMetalWarden", files }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "replays", replays }, { "counts", Counts }, { "coverage", Coverage.ToDictionary(kv => kv.Key, kv => (object)new Dictionary<string, object> { { "spawned", kv.Value[0] }, { "scripted", kv.Value[1] } }) },
            { "measuredSwitches", measured }, { "measuredAlternatives", Alternatives }, { "kitTable", table },
            { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] }, { "evidence", r[3] } }).ToList() },
            { "drillEvidence", DrillEvidence },
            { "otherObjects", cat.Types.Where(x => x.Path != null && x.Path.StartsWith(DestinyData.Folder, StringComparison.Ordinal) && !KitTable.Any(r => r[0] == x.Name) && !RiteTable.Any(r => r[0] == x.Name)).OrderBy(x => x.Name).Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "MetalWarden" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : "see kit notes" } }).ToList() },
            { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "remaining", Remaining }, { "libraryRequests", LibraryRequests }, { "changeRequests", ChangeRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes. recall:* rows count recorded Destiny-owned spawns explained by a prediction on the same tick." } };
        Out.WriteLine(GateEvidence.Line());
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        foreach (var kv in Counts) Out.WriteLine("count " + kv.Key + " " + kv.Value);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        if (outPath != "-") File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p10 " + ((Dictionary<string, object>)dist[kv.Key])["p10"] + " p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"] + " n=" + kv.Value.Count);
        foreach (var kv in Fails) foreach (var f in kv.Value.Take(4)) Out.WriteLine("FAIL " + kv.Key + ": " + f);
        Out.WriteLine("wrote " + outPath);
    }
    static readonly Dictionary<string, object> Alternatives = new Dictionary<string, object>();
    static readonly List<object> DrillEvidence = new List<object>();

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
