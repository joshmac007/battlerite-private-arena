// VareshGate.exe [gameRoot] [out.json|-] [--replays a,b] [--replays-dir <dir>[,<dir>]] [--variant name=value ...] [--data <v409 dir>] [--trace rec:from-to]
// 2026-11-30: reads every v409 AND v410 recording with the champion (v410 with the retail schema NetworkSchema.Default) plus any
// --replays-dir folder (e.g. a friend's recordings of the same matches: a recording of a match already counted replaces it only when its
// client played this champion, otherwise it is dropped; Kits/Tools/GateEvidence.cs). Report summary.byVersion = v409 / v410 / combined.
// Statements below that say "no v410 recording" predate this; the v410 evidence notes are in the report findings and dataserver/README.md.
// Replay-seeded gate for the Varesh kit scripts (Kits/Varesh/VareshKit.cs; retail folder Characters\Inhibitor, champion type Inhibitor
// 369797039 = roster ledger Varesh id). Varesh has no v410 recording and no installed v409 recording: the only evidence is three v409
// recordings in Battlerite\Old\409\ClientReplays (260428-084534, 260428-085036, 260428-160908; ~550 releases; provenance of that folder is
// unknown). They are decoded with the v409 schema (dataserver/data/v409: NetworkStructure.bin + Gameplay.go.bin); constants come from the
// v410 catalog (v409 gameplay = v410: Data host - v409 round trip.json).
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Varesh-owned object a script drives
// (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved / OnNegated like MatchSim would, and
// compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : predicted Damage by Varesh (after the host's Amplify / Weaken rule) vs his Damage stat rise (dummies: dummy Health drop)
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX / ultimate spend are skipped)
//   heal     : predicted Heal on Varesh vs his Health rise (when the recoverable ceiling leaves room)
//   shield   : predicted Shield vs the holder's Shield rise on the grant tick
//   buffs    : predicted ApplyBuff / Knockback (target, type) vs recorded Varesh-owned spawns on that target this tick (+ Duration)
//   consume  : predicted RemoveBuff vs recorded removal of that buff on the target this tick; recall of payload-less Judgement / Corruption removals
//   spawn    : predicted Spawn (Kinetic Energy impact Shatter) vs the recorded Varesh-owned spawn of that type this tick
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded; landing: Throw component landing tick vs Shatter removal
// Hit inputs (the host's component events): Hands = recorded removal Target; Shatter / Crush = Throw.Tick affected list on the landing tick;
// Powers Combined = the recorded hit effects (EffectEventSpell pair on an enemy while a fly lives); Wuju Reform = the recorded trance removal with
// the trigger payload (-436697301) is the host's negate event (OnNegated).
// Report: outputs/Data host - Varesh kit gate.json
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
using DataHost.Kits.Varesh;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class VareshGate
{
    static TextWriter Out;
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, RangeEndPayload = -1913042087, ProjWallPayload = -6723727, TriggerPayload = -436697301;
    const int ChampionId = 369797039;
    const string Champion = "Inhibitor";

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
        public double Health = double.NaN, Shield = double.NaN, Energy, Damage; public bool HaveStats;
        public bool Dead, UnHitable;
        public List<KeyValuePair<string, KitEffect>> Pending = new List<KeyValuePair<string, KitEffect>>();
        public bool Visible { get { var m = E.Movement; return m != null && m.LastSnapshotHadPosition && m.IsInLineOfSight; } }
        public bool Dummy { get { return E.TypeName == "ArenaDummy" || E.TypeName == "ArenaWalkingDummy" || E.TypeName == "ArenaRangeDummy"; } }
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
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Throw Th; public Projectile P; public EntityId Owner;
    }
    static readonly HashSet<string> Flies = new HashSet<string>(StringComparer.Ordinal) { "PowersCombinedFly1", "PowersCombinedFly2" };

    // host rules (switches)
    /// <summary>Host damage rule: damage on a target holding an Amplify buff (AmplifyFactor, e.g. Judgement) is multiplied by 1 + AmplifyFactor, unless the
    /// same tick consumes that buff; the attacker's Damage stat counts the amplified amount (27.6 = 24 x 1.15).</summary>
    static bool HostAmplify = true;
    /// <summary>Host damage rule: an attacker holding a Weaken buff (WeakenFactor) deals x (1 - WeakenFactor).</summary>
    static bool HostWeaken = true;

    static readonly Dictionary<EntityId, EntityState> AllEnt = new Dictionary<EntityId, EntityState>();
    static readonly Dictionary<EntityId, RetailType> LastCauseType = new Dictionary<EntityId, RetailType>();
    static KitEffect Marker(Live l) { return new KitEffect { Kind = (KitEffectKind)(-1), Cause = l.O != null ? l.O.Id : Id(l.E), Note = l.Type }; }

    static List<string> FindReplays(string root, string[] filter)
    {
        var dirs = GateEvidence.BaseDirs(root);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var res = new List<string>();
        foreach (var d in dirs.Where(Directory.Exists))
            foreach (var f in Directory.GetFiles(d, "*.clientreplay").OrderBy(x => x))
            {
                if (!seen.Add(Path.GetFileName(f))) continue;
                if (filter != null && !filter.Any(x => Path.GetFileName(f).Contains(x))) continue;
                ReplayHeaderInfo h; try { h = ReplayReader.ReadHeader(f); } catch { continue; }
                if (h.GameplayVersion != 409 || h.ChampionIds == null || !h.ChampionIds.Contains(ChampionId)) continue;
                res.Add(f);
            }
        return res;
    }

    static int Run(string[] args, string root)
    {
        string[] filter = null; GateEvidence.ParseArgs(args);
        string dataDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--replays") filter = args[i + 1].Split(','); if (args[i] == "--data") dataDir = args[i + 1];
            if (args[i] == "--trace") { var p = args[i + 1].Split(':', '-'); TraceRec = p[0] + "-" + p[1]; TraceFrom = int.Parse(p[2]); TraceTo = int.Parse(p[3]); }
        }
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var opts = new HashSet<string> { "--replays-dir", "--replays", "--variant", "--data", "--trace" };
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && opts.Contains(args[i - 1]))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Varesh kit gate.json");

        NetworkSchema schema = null;
        for (int attempt = 0; schema == null; attempt++)
        {
            try { schema = NetworkSchema.Load(Path.Combine(dataDir, "NetworkStructure.bin"), Path.Combine(dataDir, "Gameplay.go.bin"), new NetworkSchemaOptions { GameplayVersion = 409 }); }
            catch (IOException ex)
            {
                if (attempt > 3) throw;
                Out.WriteLine("v409 data busy (" + ex.Message.Split('\n')[0].Trim() + "); loading a temp copy");
                string tmp = Path.Combine(Path.GetTempPath(), "vareshgate-v409-" + System.Diagnostics.Process.GetCurrentProcess().Id);
                CopyDir(dataDir, tmp); dataDir = tmp;
            }
        }
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        VareshKit.Install(cat);
        var D = VareshKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(x => x.Path != null && x.Path.StartsWith(VareshData.Folder, StringComparison.Ordinal)).Select(x => x.Id));
        var replayInfo = new List<object>();
        var files = GateEvidence.Find(root, ChampionId, filter, null, FindReplays(root, filter));
        Out.WriteLine("v409 recordings with an Inhibitor: " + string.Join(", ", files.Select(Path.GetFileName)));

        foreach (var file in files)
        {
            GateEvidence.Version = GateEvidence.MetaOf(file).Version; var fschema = GateEvidence.Version == 410 ? NetworkSchema.Default : schema;
            var hdr = ReplayReader.ReadHeader(file); string rn = Path.GetFileNameWithoutExtension(file); Rec = rn;
            MapGeometry map = null;
            try { map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12"); map.SetCollision(MapGeometry.SpawnBlock, false); } catch (Exception ex) { Out.WriteLine("map " + hdr.Map + ": " + ex.GetBaseException().Message); }
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, fschema).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, fschema);
            var chars = new Dictionary<EntityId, Char>(); var varesh = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var lastCast = new Dictionary<EntityId, int>();
            var keSpawn = new Dictionary<EntityId, int>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            int ticks = 0, objects = 0, releases = 0;
            foreach (var t in w.Ticks())
            {
                ticks++;
                foreach (var e in t.Spawned) AllEnt[Id(e)] = e;
                ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                foreach (var e in t.Spawned)
                    if (e.Has("Health") && e.Has("MaxHealth"))
                    {
                        RetailState rs; RetailType ct; cat.TryGet(e.TypeId, out ct);
                        var c = new Char { E = e, Id = Id(e), Radius = ct != null && ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                        if (e.TypeName == Champion) varesh.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                if (varesh.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                {
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !varesh.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { if (it == null) continue; var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                    if (e.TypeName == Champion)
                    {
                        int n = (int)F(e, "AbilityCastCount", -1); int prev;
                        if (n >= 0) { if (lastCast.TryGetValue(Id(e), out prev) && n > prev) { releases++; Count("release " + Name(cat, TypeRef(e, "CastingAbilityType"))); } lastCast[Id(e)] = n; }
                    }
                }
                foreach (var f in varesh) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue) ctx.Aim[f] = fc.Aim.Value; }

                // --- observations this tick
                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    if (o == null) continue;
                    EntityId champ;
                    if (varesh.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (e.Has("Target") && Ref(e, "Target") != null && e.TypeName != "EffectEventSpell" && e.TypeName != "LinkEffectEventSpell") spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                foreach (var e in t.Updated) { Live lu; if (live.TryGetValue(e, out lu) && lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e); }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // 1. OnTick for objects live before this tick
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                // 2. new objects: OnSpawn + OnTick; component seeds (Projectile, Throw)
                foreach (var e in spawnedOwned)
                {
                    RetailType type; if (!cat.TryGet(e.TypeId, out type)) continue;
                    var s = KitRegistry.Get(e.TypeId);
                    if (s != null && !kitTypes.Contains(e.TypeId) && !(s.GetType().Namespace ?? "").EndsWith("Varesh")) s = null;
                    var champ = owned[Id(e)];
                    Live l = null;
                    if (kitTypes.Contains(e.TypeId) && ProjectileDef.IsProjectileFamily(type))
                    {
                        var st = Vec(e, "StartPosition"); var dir = Vec(e, "Direction"); double range = F(e, "Range", double.NaN);
                        if (st.HasValue && dir.HasValue && !double.IsNaN(range))
                            live[e] = l = new Live { E = e, Type = type.Name, Owner = champ, P = Projectile.FromSynced(ProjectileDef.For(type), Id(e), champ, (int)F(e, "Team", 0), st.Value, dir.Value, (float)range, t.Ms) };
                    }
                    if (kitTypes.Contains(e.TypeId) && ThrowDef.IsThrow(type))
                    {
                        var tp = Vec(e, "TargetPosition"); Vector2 op; ctx.TryPosition(champ, out op);
                        var st = Vec(e, "StartPosition") ?? op;
                        if (tp.HasValue)
                        {
                            float? dur = e.Has("Duration") ? (float?)F(e, "Duration", 0) : null;
                            live[e] = l = new Live { E = e, Type = type.Name, Owner = champ, Th = Throw.FromSynced(ThrowDef.For(type), Id(e), champ, (int)F(e, "Team", 0), st, tp.Value, dur, ctx.AimOf(champ) ?? new Vector2(1, 0), t.Ms) };
                        }
                    }
                    if (e.TypeName == "KineticEnergyTravel") keSpawn[Id(e)] = t.Ms;
                    if (e.TypeName == "Shatter" && Name(cat, TypeRef(e, "AbilityType")) == "KineticEnergyAbility")
                    {
                        var ke = live.Values.Where(x => x.Type == "KineticEnergyTravel" && x.Owner == champ && x.O != null).OrderBy(x => x.O.SpawnMillis).LastOrDefault();
                        if (ke != null)
                        {
                            bool contact = spawnedOwned.Any(x => x.TypeName == "EffectEventSpell");
                            Measure("KineticEnergy impact Shatter spawn age (s)" + (contact ? " with contact" : " no contact"), (t.Ms - ke.O.SpawnMillis) / 1000.0);
                            var tp = Vec(e, "TargetPosition"); Char oc;
                            if (tp.HasValue && chars.TryGetValue(champ, out oc))
                            {
                                if (oc.HasPos) Measure("KineticEnergy impact Shatter: distance to Varesh pre-move pose (m)" + (contact ? " with contact" : " no contact"), V2.Dist(tp.Value, oc.Pos));
                                if (oc.E.Movement != null && oc.E.Movement.HasPosition) Measure("KineticEnergy impact Shatter: distance to Varesh post-move pose (m)" + (contact ? " with contact" : " no contact"), V2.Dist(tp.Value, oc.E.Movement.Position));
                                Measure("KineticEnergy impact Shatter: distance to travel TargetPosition (m)" + (contact ? " with contact" : " no contact"), V2.Dist(tp.Value, ke.O.State.Vec("TargetPosition")));
                                foreach (var ev in spawnedOwned.Where(x => x.TypeName == "EffectEventSpell"))
                                {
                                    var tg = Ref(ev, "Target"); Char ec; if (tg == null || !chars.TryGetValue(tg.Value, out ec)) { EntityState te; Count("KE impact effect target not a character: " + (tg != null && AllEnt.TryGetValue(tg.Value, out te) ? te.TypeName + (te.Has("Health") ? " (has Health)" : "") : "?")); continue; }
                                    Count("KE impact effect target team " + (ec.Team == oc.Team ? "ally" : "enemy") + (ec.Dummy ? " dummy" : ""));
                                    if (ec.HasPos) Measure("KineticEnergy impact Shatter: distance to effect target pre-move (m)", V2.Dist(tp.Value, ec.Pos));
                                    if (ec.E.Movement != null && ec.E.Movement.HasPosition) Measure("KineticEnergy impact Shatter: distance to effect target post-move (m)", V2.Dist(tp.Value, ec.E.Movement.Position));
                                    if (ec.HasPos && oc.HasPos) Measure("KineticEnergy: effect target distance to Varesh pre-move (m)", V2.Dist(ec.Pos, oc.Pos));
                                }
                            }
                        }
                    }
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    if (l == null && !live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++; LastCauseType[ko.Id] = type;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts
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
                                if (view.Team != l.O.Team && Negated(ctx, l, view.Id)) continue;
                                ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, land.Target);
                            }
                    }
                }
                // consumed projectiles: recorded removal Target
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    if (l.P != null) ScoreFlight(l, rem, t, chars);
                    if (l.Th != null)
                    {
                        var pr = l.Th.Landing;
                        Check(l.Type, "landing:tick", pr != null && pr.Millis == t.Ms, "t" + t.Number + " recorded removal; predicted landing " + (pr == null ? "none" : (pr.Millis - t.Ms) + " ms off"));
                    }
                    if (l.O == null || l.P == null) continue;
                    var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target");
                    if (tf != null)
                    {
                        var tid = ParseId(tf.Value.ToString()); var view = ctx.Views.FirstOrDefault(v => tid.HasValue && v.Id == tid.Value);
                        if (tid.HasValue && view.Id == tid.Value) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                    }
                }
                // Powers Combined travel contacts: recorded hit effects on enemies while a fly lives (one per target per tick)
                {
                    var hitNow = new HashSet<EntityId>();
                    foreach (var e in spawnedOwned)
                    {
                        if (e.TypeName != "EffectEventSpell") continue;
                        var tg = Ref(e, "Target"); EntityId ch; Char tc;
                        if (tg == null || !owned.TryGetValue(Id(e), out ch) || !chars.TryGetValue(tg.Value, out tc)) continue;
                        var fly = live.Values.Where(x => x.O != null && x.Owner == ch && Flies.Contains(x.Type)).OrderBy(x => x.O.SpawnMillis).LastOrDefault();
                        if (fly == null)
                        {
                            // Kinetic Energy: the travel body touching an enemy is the impact (host travel contact)
                            var ke = live.Values.Where(x => x.O != null && x.Owner == ch && x.Type == "KineticEnergyTravel").OrderBy(x => x.O.SpawnMillis).LastOrDefault();
                            if (ke == null) { Count("hit effect without a live travel: " + tc.E.TypeName); continue; }
                            if (tc.Team == ke.O.Team || !hitNow.Add(tg.Value)) continue;
                            Count("KineticEnergyTravel contact (recorded hit effect) on " + (tc.Dummy ? "dummy" : tc.E.TypeName));
                            Measure("KineticEnergyTravel contact age (s)", (t.Ms - ke.O.SpawnMillis) / 1000.0);
                            var kv2 = ctx.Views.FirstOrDefault(v => v.Id == tg.Value);
                            if (kv2.Id == tg.Value && VareshKit.Measured.KineticImpactOnContact) { ctx.PostMove = true; ctx.Effects.Add(Marker(ke)); ke.S.OnHit(ctx, ke.O, kv2, kv2.Position); ctx.PostMove = false; }
                            continue;
                        }
                        if (tc.Team == fly.O.Team || !hitNow.Add(tg.Value)) continue;
                        Measure(fly.Type + " contact age (s)", (t.Ms - fly.O.SpawnMillis) / 1000.0);
                        var view = ctx.Views.FirstOrDefault(v => v.Id == tg.Value);
                        if (view.Id == tg.Value && !Negated(ctx, fly, view.Id)) { ctx.Effects.Add(Marker(fly)); fly.S.OnHit(ctx, fly.O, view, view.Position); }
                    }
                }
                // Wuju Reform: the recorded trigger removal is the host's negate event
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l) || l.O == null || !(l.S is WujuTranceScript)) continue;
                    bool trig = kv.Value.Record.Fields.Any(f => f.Hash == TriggerPayload);
                    Count("WujuReformTrance end: " + (trig ? "triggered" : "duration/other"));
                    if (!trig) continue;
                    ctx.Effects.Add(Marker(l)); l.S.OnNegated(ctx, l.O, default(CharacterView), new KitHitInfo { At = default(Vector2) });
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
                        string why = rem.Fields.Any(f => f.Hash == WallPayload || f.Hash == ProjWallPayload) ? KitRemoveReason.Wall : rem.Fields.Any(f => f.Hash == TriggerPayload) ? KitRemoveReason.Triggered
                            : rem.Fields.Any(f => f.Hash == ReplacedPayload) ? KitRemoveReason.Replaced : rem.Fields.Any(f => f.Name == "Target") ? KitRemoveReason.Hit
                            : rem.Fields.Any(f => f.Hash == RangeEndPayload) ? KitRemoveReason.RangeEnd : rem.Fields.Any(f => f.Name == "Duration") ? KitRemoveReason.Duration
                            : rem.Fields.Count == 0 ? KitRemoveReason.Expired : KitRemoveReason.Removed;
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                        if (l.Type == "WujuReformFly" || l.Type == "WujuReformFlyRecast") Measure("WujuReformFly removal age (s)", (t.Ms - l.O.SpawnMillis) / 1000.0);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                if (TraceRec == rn && t.Number >= TraceFrom && t.Number <= TraceTo) Trace(ctx, t, varesh, chars, spawnedOwned, removedBy, owned, cat);
                Compare(ctx, t, varesh, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D);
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
            Out.WriteLine(rn + ": Inhibitor " + string.Join(",", varesh) + " ticks " + ticks + " releases " + releases + " scripted objects " + objects);
            if (varesh.Count > 0) GateEvidence.Used(file, GateEvidence.Version);
            if (varesh.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "folder", Path.GetDirectoryName(file) }, { "gameplayVersion", hdr.GameplayVersion }, { "map", hdr.Map }, { "inhibitor", varesh.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "releases", releases }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => Name(cat, x)).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    static void ScoreFlight(Live l, RemovalRecord rem, ReplayTick t, Dictionary<EntityId, Char> chars)
    {
        var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target"); var tid = tf != null ? ParseId(tf.Value.ToString()) : null;
        bool isChar = tid.HasValue && chars.ContainsKey(tid.Value);
        bool range = rem.Fields.Any(f => f.Hash == RangeEndPayload);
        bool wall = rem.Fields.Any(f => f.Hash == ProjWallPayload);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : wall ? "wall" : "other";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr); return; }
        bool ok;
        if (kind == "hit") ok = pr != null && pr.Millis == t.Ms && pr.Kind == RemovalKind.Hit && pr.Target == tid.Value;
        else if (kind == "rangeEnd") ok = pr != null && pr.Millis == t.Ms && (pr.Kind == RemovalKind.RangeEnd || pr.Kind == RemovalKind.Pierce);
        else ok = pr != null && pr.Millis == t.Ms && pr.Kind == RemovalKind.Wall;
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // --trace <replay>:<fromTick>-<toTick>
    static string TraceRec; static int TraceFrom, TraceTo;
    static void Trace(Ctx ctx, ReplayTick t, HashSet<EntityId> varesh, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat)
    {
        var sb = new StringBuilder("T" + t.Number + " ms" + t.Ms);
        foreach (var a in varesh) { Char c; if (!chars.TryGetValue(a, out c)) continue; double dd = F(c.E, "Damage", 0) - c.Damage, de = F(c.E, "Energy", 0) - c.Energy; if (Math.Abs(dd) > 1e-3 || Math.Abs(de) > 1e-3) sb.Append(" [" + a + " dDmg " + dd.ToString("0.##") + " dEn " + de.ToString("0.##") + "]"); }
        foreach (var c in chars.Values) { if (double.IsNaN(c.Health)) continue; double dh = F(c.E, "Health", c.Health) - c.Health; if (Math.Abs(dh) > 1e-3) sb.Append(" hp" + c.Id + ":" + c.E.TypeName + "=" + dh.ToString("0.##")); }
        foreach (var kv in ctx.Buffs) foreach (var b in kv.Value) if (varesh.Contains(b.Owner)) sb.Append(" ~" + Name(cat, b.TypeId) + "@" + kv.Key);
        foreach (var e in spawnedOwned) sb.Append(" +" + e.TypeName + Id(e) + (Ref(e, "Target") != null ? "->" + Ref(e, "Target") : ""));
        foreach (var kv in removedBy) { EntityId ch; if (owned.TryGetValue(Id(kv.Key), out ch)) sb.Append(" -" + kv.Key.TypeName + Id(kv.Key) + "(" + string.Join(",", kv.Value.Record.Fields.Select(f => f.Name ?? f.Hash.ToString())) + ")"); }
        string cause = "?"; foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } sb.Append(" P:" + cause + ":" + e.Kind + (e.TypeId != 0 ? ":" + Name(cat, e.TypeId) : "") + (e.Amount != 0 ? ":" + e.Amount : "") + "->" + e.Target); }
        foreach (var a in varesh) { Char c; if (chars.TryGetValue(a, out c) && c.HasPos) { sb.Append(" pos" + a + "=" + c.Pos.X.ToString("0.00") + "," + c.Pos.Y.ToString("0.00")); foreach (var o in chars.Values) if (o.Team != c.Team && o.HasPos) sb.Append(" d" + o.Id + "=" + V2.Dist(o.Pos, c.Pos).ToString("0.00")); } }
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
        if (p[0] == "HostAmplify") { HostAmplify = p[1] == "1"; return; }
        if (p[0] == "HostWeaken") { HostWeaken = p[1] == "1"; return; }
        var f = typeof(VareshKit.Measured).GetField(p[0]);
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
            var ad = Vec(e, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) c.Aim = V2.Norm(ad.Value);
            c.Health = F(e, "Health", c.Health); c.Shield = F(e, "Shield", double.IsNaN(c.Shield) ? 0 : c.Shield); c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.Dead = F(e, "IsDead", 0) != 0 || F(e, "Health", 1) <= 0; c.UnHitable = F(e, "IsUnHitable", 0) != 0;
        }
    }

    // ------------------------------------------------------------ comparison
    /// <summary>Varesh-owned spawns that no kit script predicts by design (cast pipeline / generic objects).</summary>
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) { "KineticEnergyTravel", "PowersCombinedFly1", "PowersCombinedFly2", "WujuReformTrance", "WujuReformBuffRecast",
        "InhibitorsGuard", "RecastBuff", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell" };

    /// <summary>Host damage multiplier for one predicted Damage effect (Amplify on the target, Weaken on the attacker).</summary>
    static double DamageFactor(Ctx ctx, KitEffect ef, List<KitEffect> all)
    {
        double f = 1;
        if (HostAmplify)
            foreach (var b in ctx.BuffsOn(ef.Target))
            {
                RetailType bt; if (!ctx.Cat.TryGet(b.TypeId, out bt)) continue; float a = bt.Single("AmplifyFactor"); if (a <= 0) continue;
                if (all.Any(x => x.Kind == KitEffectKind.RemoveBuff && x.Target == ef.Target && x.TypeId == b.TypeId)) continue;   // consumed by this tick's hit
                f *= 1 + a; break;
            }
        if (HostWeaken)
            foreach (var b in ctx.BuffsOn(ef.Source))
            {
                RetailType bt; if (!ctx.Cat.TryGet(b.TypeId, out bt)) continue; float wk = bt.Single("WeakenFactor"); if (wk <= 0) continue;
                f *= 1 - wk; break;
            }
        return f;
    }

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> varesh, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, VareshData D)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        var raw = effects.Select(kv => kv.Value).ToList();
        // host damage rule applied once, on the emission tick
        for (int i = 0; i < effects.Count; i++)
        {
            var ef = effects[i].Value; if (ef.Kind != KitEffectKind.Damage) continue;
            double f = DamageFactor(ctx, ef, raw); if (Math.Abs(f - 1) < 1e-6) continue;
            ef.Amount = (float)(ef.Amount * f); effects[i] = new KeyValuePair<string, KitEffect>(effects[i].Key, ef);
            T.Add("(host damage rule applied: " + (f > 1 ? "amplify" : "weaken") + ")|" + effects[i].Key, true);
        }
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };

        foreach (var a in varesh)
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
            bool corruptedEnemy = chars.Values.Any(x => x.Team != c.Team && ctx.BuffsOn(x.Id).Any(b => b.TypeId == D.Corruption.Id && b.Owner == a));
            string dk = dmgCauses.Count == 0 ? (dd > 0.001 && dd <= 3.0 && corruptedEnemy ? "(none predicted: Corruption weaken credit, rise <= 3 while an enemy holds his Corruption)" : "(none predicted)") : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < StatTol + 0.01 * pd, "t" + t.Number + " " + a + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount + "->" + kv.Value.Target + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? (dd < 0.001 ? "(none predicted, no damage: hit objects not on the wire)" : "(none predicted)") : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " " + a + " dEnergy " + de.ToString("0.##") + " predicted " + pe);
            }
            c.Damage = dmg; c.Energy = en;
        }

        // heals
        foreach (var g in effects.Where(kv => kv.Value.Kind == KitEffectKind.Heal).GroupBy(kv => kv.Value.Target))
        {
            Char tc; if (!chars.TryGetValue(g.Key, out tc) || double.IsNaN(tc.Health)) continue;
            var causes = g.Select(kv => kv.Key).Distinct().ToList(); string hk = causes.Count == 1 ? causes[0] : "(mixed)";
            if (!t.Updated.Contains(tc.E) && !t.Spawned.Contains(tc.E)) { T.Add("(heal target not updated this tick)|" + hk, true); continue; }
            double rise = F(tc.E, "Health", tc.Health) - tc.Health, want = g.Sum(kv => kv.Value.Amount);
            double room = Math.Min(F(tc.E, "MaxHealth", 1e9), F(tc.E, "MaxRecoveryHealth", 1e9)) - tc.Health;
            if (room < want - 0.11) { T.Add("(heal capped by MaxHealth)|" + hk, true); continue; }
            Measure(hk + " heal: Health rise - predicted", rise - want);
            Check(hk, "heal", Math.Abs(rise - want) < 0.11, "t" + t.Number + " " + g.Key + " Health rise " + rise.ToString("0.##") + " predicted " + want + " [" + string.Join(",", g.Select(kv => kv.Value.Note)) + "]");
        }
        // shields
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Shield))
        {
            Char tc; if (!chars.TryGetValue(kv.Value.Target, out tc)) continue;
            if (!visible(kv.Value.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " shield", true); continue; }
            double rise = F(tc.E, "Shield", tc.Shield) - (double.IsNaN(tc.Shield) ? 0 : tc.Shield);
            Check(kv.Key, "shield", Math.Abs(rise - kv.Value.Amount) < 0.11, "t" + t.Number + " " + kv.Value.Target + " Shield rise " + rise.ToString("0.##") + " predicted " + kv.Value.Amount);
        }

        // buffs + knockbacks
        var used = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            { Char dc; if (chars.TryGetValue(ef.Target, out dc) && F(dc.E, "Health", 1) <= 0) { T.Add("(target killed by the hit)|" + kv.Key + " buff", true); continue; } }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.Knockback) { var tp = Vec(m, "TargetPosition"); Char kc; if (tp.HasValue && chars.TryGetValue(ef.Target, out kc)) {
                    if (kc.HasPos) { Measure(kv.Key + " knockback |TargetPosition - target pre-move| (m)", V2.Dist(tp.Value, kc.Pos)); Measure(kv.Key + " knockback angle(recorded, predicted dir) pre-move (deg)", RetailGeometry.AngleDeg(tp.Value - kc.Pos, ef.Direction)); }
                    if (kc.E.Movement != null && kc.E.Movement.HasPosition) Measure(kv.Key + " knockback |TargetPosition - target post-move| (m)", V2.Dist(tp.Value, kc.E.Movement.Position));
                    Vector2 vp; if (ctx.TryPosition(ef.Source, out vp) && kc.HasPos) Measure(kv.Key + " knockback angle(recorded, Varesh pre-move -> target) (deg)", RetailGeometry.AngleDeg(tp.Value - kc.Pos, kc.Pos - vp));
                    Char vc; if (chars.TryGetValue(ef.Source, out vc) && vc.E.Movement != null && vc.E.Movement.HasPosition && kc.HasPos) Measure(kv.Key + " knockback angle(recorded, Varesh post-move -> target) (deg)", RetailGeometry.AngleDeg(tp.Value - kc.Pos, kc.Pos - vc.E.Movement.Position));
                }
                if (tp.HasValue) { double dist = V2.Dist(tp.Value, ef.Position); Measure(kv.Key + " knockback TargetPosition error (m)", dist); Check(kv.Key, "knockback:targetPosition(<=0.5 m)", dist <= 0.5, "t" + t.Number + " recorded " + tp.Value + " predicted " + ef.Position); } }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || CastObjects.Contains(e.TypeName)) continue;
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + Name(cat, TypeRef(e, "AbilityType")));
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // spawns (Kinetic Energy impact Shatter)
        var usedSpawn = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Spawn))
        {
            var m = spawnedOwned.FirstOrDefault(e => !usedSpawn.Contains(e) && e.TypeId == kv.Value.TypeId);
            Check(kv.Key, "spawn:" + Name(cat, kv.Value.TypeId), m != null, "t" + t.Number + " predicted spawn not recorded this tick");
            if (m == null) continue; usedSpawn.Add(m);
            var tp = Vec(m, "TargetPosition"); if (tp.HasValue) Check(kv.Key, "spawn:position(<=0.1 m)", V2.Dist(tp.Value, kv.Value.Position) <= 0.1, "t" + t.Number + " recorded " + tp.Value + " predicted " + kv.Value.Position);
        }
        foreach (var e in spawnedOwned)
            if (e.TypeName == "Shatter" && Name(cat, TypeRef(e, "AbilityType")) == "KineticEnergyAbility")
                if (!usedSpawn.Contains(e) && spawnedOwned.Any(x => x.TypeName == "EffectEventSpell" && (Ref(x, "Target") == null || !chars.ContainsKey(Ref(x, "Target").Value))))
                    T.Add("(impact on a contact target not mirrored: warm-up dummy / not on the wire)|KineticEnergyTravel", true);
                else Check("recall:KineticEnergy impact Shatter", "explained", usedSpawn.Contains(e), "t" + t.Number + " recorded impact Shatter not predicted this tick");

        // consumption
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            if (!visible(kv.Value.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " consume", true); continue; }
            bool rec = removedBy.Keys.Any(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec, "t" + t.Number + " predicted consume of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
        }
        foreach (var kv in removedBy)
        {
            var e = kv.Key; if (e.TypeId != D.Judgement.Id && e.TypeId != D.Corruption.Id) continue;
            EntityId champ; if (!owned.TryGetValue(Id(e), out champ)) continue;
            if (kv.Value.Record.Fields.Count != 0) continue;   // Duration / replaced / round end
            bool pred = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveBuff && x.Value.TypeId == e.TypeId && x.Value.Target == Ref(e, "Target"));
            Check("recall:consume " + e.TypeName, "explained", pred, "t" + t.Number + " recorded consumption of " + e.TypeName + " on " + Ref(e, "Target"));
        }
    }

    const double StatTol = 0.101;
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"HandOfCorruption","Projectile","script","M1 flight = Projectile (consumed by the first hit); Damage 14 + EnergyGain 8; Corruption (HandOfCorruptionBuff, Weaken 0.15) DebuffDuration 5 (replaces the previous one)","HandOfCorruption;recall:HandOfCorruptionBuff"},
        new[]{"HandOfJudgement","Projectile","script","M2 flight = Projectile; Damage 22 (+Devastation 3) + EnergyGain 10; Judgement (HandOfJudgementBuff, Amplify 0.15) DebuffDuration 5","HandOfJudgement;recall:HandOfJudgementBuff"},
        new[]{"HandOfPunishment","Projectile","script","EX M2 flight; Damage 16, Judgement + Corruption 5 s, Varesh heals Healing 6 (v410 confirmed: 7 releases in 261130-050811/053559, 18/18 checks)","HandOfPunishment"},
        new[]{"Shatter","Strikes","script","Throw landing (TimeUntilHit 0.7, Radius 1.5); per enemy Damage 12 + Fracture 2 + consume (Judgement: +BonusDamage 6, Silence BuffTypeDuration / Mute 1 s; Corruption: GradualSlow 1 s, Varesh heals 6); EnergyGain 5 once","Shatter;recall:Silence;recall:GradualSlow;recall:consume HandOfJudgementBuff;recall:consume HandOfCorruptionBuff"},
        new[]{"Crush","Strikes","script","EX Shatter: same script, Radius 1.75, TimeUntilHit 0.6, Knockback 5 m / 0.45 s from the landing point (v410 confirmed: 5 releases, 18/19; one knockback TargetPosition 0.9 m off)","Crush"},
        new[]{"KineticEnergyTravel","Movement","script","EX travel (fixed 7 m); spawns ImpactObject Shatter at TargetPosition at age PreWaitTime + Duration - 0.1 s (measured)","KineticEnergyTravel;recall:KineticEnergy impact Shatter"},
        new[]{"WujuReformTrance","Effects","script","counter trance 1.2 s (DirectHitCounter); on a negated hit: EnergyGain 5 + TriggerBuff WujuReformFly on Varesh","WujuReformTrance;recall:WujuReformFly"},
        new[]{"WujuReformFly","Movement","script","TravelBuff; landing at age PreWaitTime + Duration (0.8 s, post-move): every enemy within Radius 2: Knockback 3.5 m / 0.3 s away from the landing pose + Shatter consume (bonus damage 6 on Judgement only, no base damage)","WujuReformFly;recall:Knockback"},
        new[]{"PowersCombinedFly1","Movement","script","ultimate TravelBuff 6.5 m; host travel contacts: Damage 24 once per fly + Judgement + Corruption 5 s","PowersCombinedFly1"},
        new[]{"PowersCombinedFly2","Movement","script","recast flies (cast pipeline; MaxRecasts 2, Absolute Power 3): same script","PowersCombinedFly2"},
        new[]{"InhibitorsGuard","Effects","script","shield buff from the SingleTarget cast (ally or self): ShieldAmount 28 + Wonder WonderHealth 10, Duration 2.5","InhibitorsGuard"},
        new[]{"HandOfCorruptionBuff","Effects","generic","Weaken 0.15 (Effects mods); consumed by Shatter / Wuju landing; Varesh's Damage stat counts the prevented damage (+0.4 rises)","(none predicted: Corruption weaken credit, rise <= 3 while an enemy holds his Corruption)"},
        new[]{"HandOfJudgementBuff","Effects","generic","Amplify 0.15 (host damage rule; amplified damage counts in the attacker's Damage stat: 27.6 = 24 x 1.15); consumed by Shatter / Wuju landing","(host damage rule applied: amplify)"},
    };
    static readonly string[][] RiteTable = {
        new[]{"FractureUpgrade","script","Shatter hits +BonusDamage 2 (14 / 20 observed); FractureCharges 3 on the ability (cast pipeline)","equipped in all evidence"},
        new[]{"MuteUpgrade","script","Judgement consume Silence lasts SilenceDuration 1 s (BuffTypeDuration 0.5 otherwise)","equipped"},
        new[]{"WonderUpgrade","script","Inhibitor's Guard shield +WonderHealth 10 (38 observed)","equipped"},
        new[]{"RuinUpgrade","exception","Wuju Reform: Shatter cooldown -1.5 s (cooldowns not on the wire)","equipped, not observable"},
        new[]{"AbsolutePowerUpgrade","generic","Powers Combined MaxRecasts 3 (cast pipeline): 3 recast flies observed","equipped"},
        new[]{"DevastationUpgrade","script","Hand of Judgement / Punishment +BonusDamage 3 (CooldownReduction 1 not modelled)","equipped v410 (261130-053559 both clients): Judgement damage checks pass"},
        new[]{"PerpetuityUpgrade","script","consume GradualSlow +SnareBonusDuration 0.25 (data-only reading)","equipped v410 training (no Shatter consume while equipped: unexercised)"},
        new[]{"FervorUpgrade","script","Hand of Corruption hit grants FervorBuff (haste stacks) 5 s (data-only)","no evidence"},
        new[]{"ZealNewUpgrade","exception","Inhibitor's Guard: consume on ZealRadius 2.4 / heal 16 (trigger unknown; not modelled)","equipped v410 training (3 Guards; no consume seen)"},
        new[]{"CelerityUpgrade","exception","Inhibitor's Guard haste / damage factor (not modelled)","equipped v410 (053559); candidate cause of Hand of Corruption damage +1.2 / +2.1 above prediction (2 ticks)"},
        new[]{"ReturnUpgrade","exception","Wuju Reform recast ability for 3 s (cast pipeline swap; WujuReformRecastAbility objects share the scripts)","v410 confirmed: 5 WujuReformRecastAbility releases"},
        new[]{"LawBenderUpgrade","exception","Shatter: Inhibitor's Guard cooldown -4 s (not on the wire)","equipped v410 training only briefly (4 Shatters)"},
        new[]{"KineticCorruptionUpgrade","exception","Kinetic Energy: Corruption debuff + cooldown (trigger unknown; not modelled)","equipped v410 (053559): 4 Hand of Corruption buffs from KineticEnergyAbility unexplained (recall) = this rite"},
        new[]{"SynergyUpgrade","exception","Judgement / Corruption BonusFactor 0.07 (not modelled)","no evidence"},
        new[]{"InhibitorUpgrade","generic","ability swap Shatter -> InihibitorShatterAbility (move while casting; cast pipeline)","v410 confirmed: 39 InihibitorShatterAbility releases"},
    };

    static readonly List<string> Findings = new List<string> {
        "Varesh's retail folder is Characters\\Inhibitor (champion type Inhibitor 369797039 = roster ledger Varesh id; roster inventory object 'Inhibitor'). No v410 and no installed v409 recording has an Inhibitor; the evidence is three v409 recordings in Battlerite\\Old\\409\\ClientReplays (260428-084534, 260428-085036, 260428-160908) of unknown provenance, decoded with dataserver/data/v409 and scored against the v410 catalog constants. One Varesh per recording (6 champion entities over the rounds), always the same rite set: Mute, Wonder, Fracture, Ruin, Absolute Power.",
        "Shatter consume: a Shatter landing consumes Judgement (+BonusDamage 6, Silence; with Mute the Silence lasts 1 s) and Corruption (GradualSlow BuffType2Duration 1 s, Varesh heals BonusHealing 6) on each enemy in the area. Observed damage 14 on a corrupted target and 20 on a judged one (12 + Fracture 2 + 6). The consumed buffs are removed without payload on the landing tick.",
        "Judgement is an Amplify: Powers Combined hits on a judged target deal 24 x 1.15 = 27.6 and Varesh's Damage stat rises 27.6. The hit that consumes Judgement is not amplified. Corruption (Weaken 0.15) credits the prevented damage to Varesh's Damage stat (rises of 0.3-0.5 with no Varesh hit).",
        "Wuju Reform: the trance ends with payload -436697301=True when it negates a hit; on that tick Varesh gains EnergyGain 5 and WujuReformFly spawns. The fly lands at age 0.8 s (PreWaitTime 0.6 + Duration 0.2; removal 1-2 ticks later): enemies within Radius 2 get Knockback 3.5 m / 0.3 s and the Shatter consume (Silence + GradualSlow + heal 6; a consumed Judgement deals 6, no Shatter base damage).",
        "Kinetic Energy: KineticEnergyTravel (fixed 7 m) spawns its ImpactObject Shatter (AbilityType KineticEnergyAbility) at TargetPosition about 0.8 s after the spawn, ~0.1 s before the travel ends; the Shatter consumes like a normal Shatter.",
        "Powers Combined: each fly hits each enemy it passes once (two EffectEventSpell per contact), Damage 24 + Judgement + Corruption 5 s (replacing the previous pair). Recasts (PowersCombinedFly2) spawn when the previous fly ends; Absolute Power allows 3.",
        "Inhibitor's Guard: shield 28 + Wonder 10 = 38 on the targeted ally (or self) on the spawn tick.",
        "Warm-up: Varesh's Hand projectiles are not on the wire in the warm-up (energy rises without a projectile), scored as '(none predicted, no damage: hit objects not on the wire)'.",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Effects / DamageResolver: Amplify (AmplifyFactor) on the target and Weaken (WeakenFactor) on the attacker scale damage, and the attacker's Damage stat counts the scaled amount (Judgement: 27.6); the hit that consumes the Amplify buff is not amplified. The gate applies this as a host rule (HostAmplify / HostWeaken switches).",
        "Effects: Weaken credit - the Weaken owner's Damage stat rises by the damage the weakened attacker did not deal (Varesh +0.4 when a corrupted enemy hits for 2.55 instead of 3).",
        "Movement/TravelBuff: a contact event for travel buffs that hit along the path (PowersCombinedFly1/2 Radius 0.75): each enemy once per fly; the gate uses the recorded hit effects. Also a landing event (age >= PreWaitTime + Duration, post-move) for WujuReformFly and an impact-object spawn (ImpactObject at TargetPosition, ~0.1 s before the end) for KineticEnergyTravel.",
        "Effects/Trance: DirectHitCounter trances (WujuReformTrance) should call OnNegated when they negate a direct hit and end with the trigger payload (-436697301=True); the gate drives OnNegated from the recorded removal.",
        "KitApi (additive, optional): a KitEffect field or Note convention for 'consumes buff X' already exists (RemoveBuff); no change required. A shared 'consume' helper could live in Effects since Shatter, Crush and the Wuju landing (ShatterSpell) share it.",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(';');
            var keys = T.C.Keys.Where(k => prefixes.Any(p => k.StartsWith(p + "|", StringComparison.Ordinal))).ToList();
            bool info = row[4].StartsWith("(");
            if (!info) GateEvidence.Row(keys);
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]);
            if (!info) { tn += n; tp += p2; }
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = info ? row[2] + ", host rule / informational" : n == 0 ? row[2] + ", no v409 checks" : 100.0 * p2 / n >= 95 ? row[2] + ", gated" : row[2] + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(22) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        foreach (var kv in T.C.Where(kv => !KitTable.Any(r => r[4].Split(';').Any(p => kv.Key.StartsWith(p + "|", StringComparison.Ordinal)))))
            Out.WriteLine("  other " + kv.Key + " " + kv.Value[1] + "/" + kv.Value[0]);
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p10", Math.Round(l[(int)(l.Count * 0.1)], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = VareshKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(VareshKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        measured["HostAmplify (gate host rule)"] = HostAmplify; measured["HostWeaken (gate host rule)"] = HostWeaken;
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Varesh kit scripts (dataserver/Kits/Varesh; retail folder Characters\\Inhibitor, champion type Inhibitor 369797039) replay-seeded against the three v409 recordings with an Inhibitor (Battlerite\\Old\\409\\ClientReplays; provenance of that folder unknown), decoded with dataserver/data/v409 (v409 gameplay = v410). Effects predicted by the scripts are compared with the recorded server on the same tick. Hand flights use the Projectile component on the recorded spawn seed and the recorded removal Target as the hit; Shatter landings use the Strikes Throw component; Powers Combined contacts are the recorded hit effects; the Wuju Reform negate event is the recorded trigger removal." },
            { "summary", new Dictionary<string, object> { { "byVersion", GateEvidence.Summary() }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "replays", replays }, { "counts", Counts }, { "measuredSwitches", measured }, { "switchAlternatives", Alternatives }, { "kitTable", table }, { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] }, { "evidence", r[3] } }).ToList() },
            { "otherObjects", cat.Types.Where(x => x.Path != null && x.Path.StartsWith(VareshData.Folder, StringComparison.Ordinal) && !KitTable.Any(r => r[0] == x.Name) && !RiteTable.Any(r => r[0] == x.Name)).OrderBy(x => x.Name).Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "Inhibitor" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : "no v409 evidence (legacy / rite variant; scripts registered where named)" } }).ToList() },
            { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "secondaryEvidence", SecondaryEvidence }, { "remaining", Remaining }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes. recall:* rows count recorded Varesh-owned spawns / consumptions explained by a prediction on the same tick. Rows starting with '(' are excluded from the attributed totals." } };
        Out.WriteLine(GateEvidence.Line());
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        foreach (var kv in Counts) Out.WriteLine("count " + kv.Key + " " + kv.Value);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        if (outPath != "-") File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p10 " + ((Dictionary<string, object>)dist[kv.Key])["p10"] + " p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"] + " n=" + kv.Value.Count);
        Out.WriteLine("wrote " + outPath);
    }

    /// <summary>Alternative rates for the measured switches: kit table rate with the switch flipped (default 1095/1109 = 98.74%), from
    /// VareshGate --variant runs (2026-11-29).</summary>
    static readonly Dictionary<string, object> Alternatives = new Dictionary<string, object> {
        { "FractureAddsDamage=0", "95.76% (1062/1109): Shatter 88.35%; consumes deal 12 / 18 instead of the recorded 14 / 20" },
        { "MuteSetsSilenceDuration=0", "97.29% (1079/1109): Silence durations 0.5 vs recorded 1.0" },
        { "CorruptionConsumeHeals=0", "98.81% (1078/1091) but only because 18 heal checks vanish; with the rule the heal checks pass 17/18 (+6 Health rises on the consume tick)" },
        { "WujuLandingConsumes=0", "97.60% (1059/1085): 5 GradualSlow / 1 Silence / consume recalls unexplained" },
        { "WujuLandingKnockback=0", "98.26% (1075/1094): 5 recorded Knockbacks unexplained" },
        { "WujuKnockbackFromCenter=0 (KnockbackRange from the target)", "98.29% (1090/1109): TargetPosition 0/5 within 0.5 m (1.5-1.9 m off)" },
        { "TargetRadiusInAreas=0", "98.17% (1075/1095): two Wuju landings at 2.4 m miss; Shatter consume set unchanged (the Throw component already adds the target radius)" },
        { "KineticImpactWithoutContact=1", "97.25% (1098/1129): 13 extra impacts predicted for travels that touched nobody" },
        { "KineticImpactAtTarget=0 (impact at Varesh's pose)", "97.75% (1084/1109): spawn position 0/11 within 0.1 m" },
        { "ScriptFindsKineticContact=1, KineticImpactOnContact=0 (script contact finder, slack 0 / 0.2 / 0.4)", "97.64% / 97.37% / 96.55%: impact tick 5/11, 4/12, 0/13; the travel contact must come from the host (recorded hit effect)" },
        { "HostAmplify=0", "97.29% (1079/1109): 16 damage checks on judged targets fail (27.6 vs 24, 16.1 vs 14)" },
        { "HostWeaken=0", "98.74%: no evidence (Varesh never weakened while hitting)" },
        { "HandAppliesDebuff=0", "91.45% (888/971)" },
        { "ShatterEnergyOncePerObject=0", "98.74%: not settled (no Shatter hit two enemy characters in the evidence; Croak's Toxin Muck measured per-character energy)" },
    };
    static readonly List<string> SecondaryEvidence = new List<string> {
        "outputs/Data host - drills.md (Varesh, 46 drill scenarios, 8 failing): the drills expected Shatter / Crush (and the Fracture / Inhibitor / Law Bender variants) to apply HandOfCorruptionBuff because Shatter carries a HandOfCorruptionSpell constant. The recordings settle it: 106 Shatter landings never apply Corruption (all 51 HandOfCorruptionBuff spawns come from Hand of Corruption (46) or Powers Combined (5)); Shatter consumes it. The kit follows the recordings, so those 7 drill expectations are wrong, not the kit.",
        "Drill Varesh.HandOfPunishmentAbility.EX.ex.EnemyBehindWall (projectile contact vs map pass order) is a Projectile component question; Hand of Punishment has no release in the evidence (data-only).",
        "Data-only rules (no release / not equipped in the evidence): Hand of Punishment (Damage 16, both debuffs, Healing 6 to Varesh), Crush (Radius 1.75, Knockback 5 / 0.45 from the landing point), Devastation, Perpetuity, Fervor, Zeal, Celerity, Return, Law Bender, Kinetic Corruption, Synergy, Inhibitor; Hand of Corruption HealAmount 2 (trigger unknown, not modelled).",
    };
    static readonly List<string> Remaining = new List<string> {
        "Evidence volume: 3 recordings of unknown provenance (Old/409/ClientReplays), one rite set (Mute, Wonder, Fracture, Ruin, Absolute Power); no Hand of Punishment, Crush or non-equipped rite. Those scripts are data-only.",
        "Corruption weaken credit: 30 small Damage-stat rises (0.3-2.2) while an enemy holds Varesh's Corruption are the prevented damage credited to Varesh; not predicted (needs the weakened attacker's hits; host Effects rule). 7 further unpredicted rises <= 2.2 without a corrupted enemy are open.",
        "Kinetic Energy contact: impact = first enemy the travel body touches (recorded hit effect); a script-side finder (Radius 0.75 + target radius) gets 5/11 ticks right, so a host travel-contact rule is still to be measured. Travels that touch nobody spawn no Shatter (13/13). 13 impacts on warm-up dummies whose entities are not mirrored are not scored.",
        "Powers Combined contacts are the recorded hit effects (5 contacts); a travel contact finder (Radius 0.75) is not scored.",
        "Wuju Reform: the negate event is the recorded trigger removal; which hits the trance negates (projectiles, melee, areas?) is the host's DirectHitCounter rule and is not scored here. 11 trances expired without trigger.",
        "Shatter t3216 (260428-084534): two consume targets predicted by the Throw area, one recorded (edge contact); Shatter EnergyGain once vs per character settled by v410: per character hit (261130-053605: 10 for two dummies, 3/3).",
        "Hand flights: 1 wall and 1 range end mis-timed, 2 hits on the wrong tick (Projectile component).",
        "Cooldown rites (Ruin, Law Bender, Devastation CooldownReduction) are not on the wire.",
    };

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
