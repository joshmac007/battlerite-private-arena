// IvaGate.exe [gameRoot] [out.json|-] [--replays a,b] [--replays-dir <dir>[,<dir>]] [--max N] [--variant name=value ...] [--data <v409 dir>] [--trace <replay>:<from>-<to>]
// 2026-11-30: reads every v409 AND v410 recording with the champion (v410 with the retail schema NetworkSchema.Default) plus any
// --replays-dir folder (e.g. a friend's recordings of the same matches: a recording of a match already counted replaces it only when its
// client played this champion, otherwise it is dropped; Kits/Tools/GateEvidence.cs). Report summary.byVersion = v409 / v410 / combined.
// Statements below that say "no v410 recording" predate this; the v410 evidence notes are in the report findings and dataserver/README.md.
// Replay-seeded gate for the Iva kit scripts (Kits/Iva/IvaKit.cs; retail folder Characters\Engineer, champion type Engineer 842211418).
// Iva has no v410 recording: the gate runs on the v409 recordings (header GameplayVersion 409, installed ClientReplays plus the extra
// Old\409\ClientReplays copies) decoded with the v409 schema in dataserver/data/v409 (NetworkStructure.bin + Gameplay.go.bin). v409 and
// v410 differ only in SharedSeason* types (outputs/Data host - v409 round trip.json), so constants come from the v410 RetailCatalog.
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Iva-owned object a script drives
// (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like MatchSim would, and compares the
// emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Iva vs her Damage stat rise (dummy targets: dummy Health drop)
//   energy   : predicted EnergyGain vs her Energy rise (ticks where Energy fell = EX / ultimate spend are skipped)
//   buffs    : predicted ApplyBuff (target, type) vs recorded Iva-owned buff spawns on that target this tick (+ Duration)
//   knockback: predicted Knockback vs recorded spawn (type, Duration exact, TargetPosition distance)
//   shield   : predicted Shield grant vs the target's Shield rise
//   spawn    : predicted Spawn (Conductor bounce) vs recorded Iva-owned spawn of that type this tick
//   consume  : predicted RemoveBuff vs recorded removal of that buff on the target this tick
//   recall   : recorded Iva-owned kit buff spawns / bounce spawns explained by a prediction on the same tick
//   flight   : Projectile component (replay seed; bounce legs held for BounceDelay) removal tick/kind/target vs recorded; pierce lists
//              vs the synced Targets list
// Hit inputs (the host's component events): consumed projectiles = recorded removal Target; piercing projectiles (MachineGunProjectile)
// = new entries of the synced Targets list; melee (OilBlaster) = new entries of the recorded TargetsHit list.
// Report: outputs/Data host - Iva kit gate.json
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
using DataHost.Kits.Iva;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class IvaGate
{
    static TextWriter Out;
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, RangeEndPayload = -1913042087, ProjWallPayload = -6723727;
    const string Champion = "Engineer";
    const int ChampionId = 842211418;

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
        if (!pass && detail != null) { detail = Rec + " " + detail; List<string> l; if (!Fails.TryGetValue(obj + "|" + check, out l)) Fails[obj + "|" + check] = l = new List<string>(); if (l.Count < 12) l.Add(detail); }
    }
    static readonly SortedDictionary<string, List<double>> Dist = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
    static void Measure(string k, double v) { List<double> l; if (!Dist.TryGetValue(k, out l)) Dist[k] = l = new List<double>(); l.Add(v); }
    static readonly SortedDictionary<string, int[]> Coverage = new SortedDictionary<string, int[]>(StringComparer.Ordinal);   // type -> [spawned, scripted]

    // ------------------------------------------------------------ mirrors
    sealed class Char
    {
        public EntityState E; public EntityId Id; public int Team; public float Radius = 0.5f;
        public Vector2 Pos, PrevPos; public bool HasPos, HasPrev; public Vector2? Aim;
        public int CastingPrev; public double Health, Energy, Damage, Healing, DmgStat = double.NaN, ShieldPrev = double.NaN; public bool HaveStats;
        public bool Dead, UnHitable, Dummy;
        public List<KeyValuePair<string, KitEffect>> Pending = new List<KeyValuePair<string, KitEffect>>();
        public bool Visible { get { var m = E.Movement; return m != null && m.LastSnapshotHadPosition && m.IsInLineOfSight; } }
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
        public bool TryPosition(EntityId id, out Vector2 p) { Char c; p = default(Vector2); if (!Chars.TryGetValue(id, out c)) return false; if (PostMove && c.E.Movement != null && c.E.Movement.HasPosition) { p = c.E.Movement.Position; return true; } if (c.HasPos) { p = c.Pos; return true; } return false; }
        public Vector2? AimOf(EntityId c) { Vector2 v; return Aim.TryGetValue(c, out v) ? v : (Vector2?)null; }
        public void Emit(KitEffect e) { Effects.Add(e); }
    }
    sealed class Live
    {
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Projectile P; public EntityId Owner;
        public HashSet<EntityId> PierceSeen;
    }

    static List<string> FindReplays(string root, string extraDir, string[] filter, int max)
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
        if (max > 0 && res.Count > max)
        {
            // even subsample over the sorted list (keeps both sets)
            var pick = new List<string>(); for (int i = 0; i < max; i++) pick.Add(res[(int)((long)i * res.Count / max)]); res = pick;
        }
        return res;
    }

    static int Run(string[] args, string root)
    {
        string[] filter = null; int max = 0; string dataDir = null; GateEvidence.ParseArgs(args);
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--replays") filter = args[i + 1].Split(',');
            if (args[i] == "--max") max = int.Parse(args[i + 1]);
            if (args[i] == "--data") dataDir = args[i + 1];
            if (args[i] == "--variant") SetVariant(args[i + 1]);
            if (args[i] == "--trace") { var p = args[i + 1].Split(':', '-'); TraceRec = p[0] + "-" + p[1]; TraceFrom = int.Parse(p[2]); TraceTo = int.Parse(p[3]); }
        }
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var opts = new HashSet<string> { "--replays-dir", "--replays", "--variant", "--max", "--data", "--trace" };
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && opts.Contains(args[i - 1]))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Iva kit gate.json");
        if (dataDir == null) dataDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
        NetworkSchema schema = null;
        for (int attempt = 0; schema == null; attempt++)
        {
            try { schema = NetworkSchema.Load(Path.Combine(dataDir, "NetworkStructure.bin"), Path.Combine(dataDir, "Gameplay.go.bin"), new NetworkSchemaOptions { GameplayVersion = 409 }); }
            catch (IOException ex) { if (attempt > 20) throw; Out.WriteLine("v409 schema busy (" + ex.Message + "), retrying"); System.Threading.Thread.Sleep(3000); }
        }
        CharsNow = null; Bounces = new Dictionary<EntityState, KitEffect>();
        IvaKit.CastingAbilityNow = (c, id) => { Char ch; if (CharsNow == null || !CharsNow.TryGetValue(id, out ch)) return 0; return TypeRef(ch.E, "CastingAbilityType"); };
        IvaKit.ReleasedAbility = (c, id) => { int ab; return ReleasedNow != null && ReleasedNow.TryGetValue(id, out ab) ? ab : 0; };
        IvaKit.CastingAbility = (c, id) => { Char ch; if (CharsNow == null || !CharsNow.TryGetValue(id, out ch)) return 0; return UsePrevCasting ? ch.CastingPrev : TypeRef(ch.E, "CastingAbilityType"); };

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        IvaKit.Install(cat);
        var D = IvaKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(IvaData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var kitAbilities = new HashSet<int>(cat.Types.Where(t => kitTypes.Contains(t.Id) && t.Is("Ability")).Select(t => t.Id));
        var replayInfo = new List<object>();
        var files = GateEvidence.Find(root, ChampionId, filter, null, FindReplays(root, Path.Combine(root, @"Old\409\ClientReplays"), filter, max));
        Out.WriteLine("v409 recordings with an Engineer: " + files.Count);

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
            var chars = new Dictionary<EntityId, Char>(); var iva = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var wallRule = new Dictionary<EntityState, KitEffect>();   // recorded KnockbackWallEffect -> predicted knockback carrying the wall payload
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs }; CharsNow = chars;
            int ticks = 0, objects = 0;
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
                            if (e.TypeName == Champion) iva.Add(c.Id);
                        }
                    foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                    ctx.Views.Clear();
                    foreach (var c in chars.Values)
                        ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                    if (iva.Count == 0) { Advance(chars, t); continue; }
                    foreach (var e in t.Spawned.Concat(t.Updated))
                        if (e.TypeName == "BattleriteStateSystem")
                        {
                            var o = Ref(e, "Owner"); if (o == null || !iva.Contains(o.Value)) continue;
                            var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                            var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                            if (s.Count > 0) rites[o.Value] = s;
                        }
                    foreach (var f in iva) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue) ctx.Aim[f] = fc.Aim.Value; }

                    // --- observations this tick
                    var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                    foreach (var e in t.Spawned)
                    {
                        var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                        if (o == null) continue;
                        EntityId champ;
                        if (iva.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                        owned[Id(e)] = champ; spawnedOwned.Add(e);
                        if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                    }
                    ReleasedNow.Clear();
                    foreach (var e in t.Spawned) { var ow = Ref(e, "Owner") ?? Ref(e, "OriginalOwner"); int ab = TypeRef(e, "AbilityType"); if (ow.HasValue && ab != 0 && chars.ContainsKey(ow.Value) && !ReleasedNow.ContainsKey(ow.Value)) ReleasedNow[ow.Value] = ab; }
                    var removedBy = new Dictionary<EntityState, RemovedEntity>();
                    foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                    foreach (var e in t.Updated)
                    {
                        Live lu; if (!live.TryGetValue(e, out lu)) continue;
                        if (lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e);
                        // bounce leg released: the recorded leg start / direction (host: the bounce target pick; scored as a spawn prediction)
                        if (lu.P != null && lu.P.State.Bool("IsDelayingBounce") && e.Has("IsDelayingBounce") && F(e, "IsDelayingBounce", 1) == 0)
                        { var st = Vec(e, "StartPosition"); var dr = Vec(e, "Direction"); if (st.HasValue && dr.HasValue) lu.P.SetBounceLeg(st.Value, dr.Value); }
                    }
                    ctx.Effects.Clear(); ctx.PostMove = false;
                    // 1. OnTick for objects live before this tick
                    foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                    // 2. new objects: OnSpawn + OnTick
                    foreach (var e in spawnedOwned)
                    {
                        RetailType type; if (!cat.TryGet(e.TypeId, out type)) continue;
                        var s = KitRegistry.Get(e.TypeId);
                        if (s != null && !kitTypes.Contains(e.TypeId)) s = null;   // other kits' scripts on shared types are not Iva's
                        var champ = owned[Id(e)];
                        if (kitTypes.Contains(e.TypeId)) { int[] cv; if (!Coverage.TryGetValue(e.TypeName, out cv)) Coverage[e.TypeName] = cv = new int[2]; cv[0]++; if (s != null) cv[1]++; }
                        if (ProjectileDef.IsProjectileFamily(type) && kitTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live);
                        if (s == null) continue;
                        var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                        if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                        for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                        Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                        l.O = ko; l.S = s; objects++; LastCauseType[ko.Id] = type;
                        ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                    }
                    // 3. contacts: projectile flights, pierce lists (synced Targets), consumed-projectile hits (removal Target)
                    foreach (var l in live.Values.ToList())
                    {
                        if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                        if (l.O != null && l.P != null && l.P.Def.Piercing && (t.Spawned.Contains(l.E) || t.Updated.Contains(l.E)))
                        {
                            if (l.PierceSeen == null) l.PierceSeen = new HashSet<EntityId>();
                            foreach (var tid in List(l.E, "Targets"))
                            {
                                if (!l.PierceSeen.Add(tid)) continue;
                                var view = ctx.Views.FirstOrDefault(v => v.Id == tid);
                                if (view.Id != tid) continue;
                                bool comp = l.P.PierceHits.Contains(tid);
                                Check(l.Type, "pierce:componentListHas", comp, "t" + t.Number + " recorded pierce of " + tid + " not in component list [" + string.Join(",", l.P.PierceHits) + "]");
                                ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position);
                            }
                        }
                        if (l.O != null && l.P == null && l.O.Type.Is("Melee") && (t.Spawned.Contains(l.E) || t.Updated.Contains(l.E)))
                        {
                            if (l.PierceSeen == null) l.PierceSeen = new HashSet<EntityId>();
                            foreach (var tid in List(l.E, "TargetsHit"))
                            {
                                if (!l.PierceSeen.Add(tid)) continue;
                                var view = ctx.Views.FirstOrDefault(v => v.Id == tid);
                                if (view.Id != tid) continue;
                                Vector2 op; ctx.TryPosition(l.Owner, out op);
                                ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, op);
                            }
                        }
                    }
                    foreach (var kv in removedBy)
                    {
                        Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                        var rem = kv.Value.Record;
                        if (l.P != null) ScoreFlight(l, rem, t, chars);
                        if (l.O == null || l.P == null || l.P.Def.Piercing) continue;
                        var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target");
                        if (tf != null)
                        {
                            var tid = ParseId(tf.Value.ToString()); var view = ctx.Views.FirstOrDefault(v => tid.HasValue && v.Id == tid.Value);
                            if (tid.HasValue && view.Id == tid.Value) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                        }
                    }
                    // 4. post-move: OnMoved, then removals (post-move owner pose)
                    ctx.PostMove = true;
                    foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                    foreach (var kv in removedBy)
                    {
                        var rem = kv.Value.Record;
                        KitEffect kb;
                        if (wallRule.TryGetValue(kv.Key, out kb))
                        {
                            // host generic rule: a KnockbackWallEffect stopped by a wall applies its WallCollisionBuffType for WallCollisionBuffDuration
                            if (rem.Fields.Any(f => f.Hash == WallPayload) && kb.Payload != null)
                            {
                                ctx.Effects.Add(new KitEffect { Kind = (KitEffectKind)(-1), Note = "KnockbackWallEffect(BlackPowder wall)" });
                                ctx.Effects.Add(new KitEffect { Kind = KitEffectKind.ApplyBuff, Source = kb.Source, Target = kb.Target, TypeId = (int)kb.Payload["WallCollisionBuffType"], Duration = (float)kb.Payload["WallCollisionBuffDuration"], Cause = kb.Cause, Note = "wall stop" });
                            }
                            wallRule.Remove(kv.Key);
                        }
                        Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                        if (l.O != null)
                        {
                            string why = rem.Fields.Any(f => f.Hash == WallPayload || f.Hash == ProjWallPayload) ? "Wall" : rem.Fields.Any(f => f.Name == "Interrupted") ? "Interrupted" : rem.Fields.Any(f => f.Hash == ReplacedPayload) ? "Replaced"
                                : rem.Fields.Any(f => f.Name == "LastTick") ? "LastTick" : rem.Fields.Any(f => f.Hash == RangeEndPayload) ? "RangeEnd" : rem.Fields.Any(f => f.Name == "Duration") ? "Duration" : rem.Fields.Count == 0 ? "Expired" : "removed";
                            ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                        }
                        live.Remove(kv.Key);
                    }
                    ctx.PostMove = false;
                    if (TraceRec == Rec && t.Number >= TraceFrom && t.Number <= TraceTo) Trace(ctx, t, iva, chars, spawnedOwned, removedBy, owned, cat);
                    // 5. compare
                    Compare(ctx, t, iva, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live, kitTypes, kitAbilities, wallRule);
                    // 6. mirrors
                    foreach (var r in t.Removed)
                    {
                        if (r.Final == null) continue; KitBuffView bv;
                        if (buffEnt.TryGetValue(r.Final, out bv)) { buffEnt.Remove(r.Final); List<KitBuffView> lst; if (buffs.TryGetValue(bv.Target, out lst)) lst.RemoveAll(x => x.Id == bv.Id); }
                    }
                    foreach (var e in t.Spawned)
                    {
                        var tg = Ref(e, "Target"); if (tg == null || e.Has("StartPosition")) continue;
                        var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0), Stacks = Math.Max(1, (int)F(e, "Stacks", 1)) };
                        buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                    }
                    Advance(chars, t);
                }
            }
            catch (Exception ex) { Out.WriteLine(Rec + ": replay aborted: " + ex.GetBaseException().Message); }
            Out.WriteLine(Rec + ": Engineer " + string.Join(",", iva) + " ticks " + ticks + " scripted objects " + objects);
            if (iva.Count > 0) GateEvidence.Used(file, GateEvidence.Version);
            if (iva.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "set", file.IndexOf(@"Old\409", StringComparison.OrdinalIgnoreCase) >= 0 ? "Old\\409 extra" : "installed" }, { "map", hdr.Map }, { "matchType", hdr.MatchType },
                    { "engineer", iva.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat, files.Count);
        return 0;
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        if (p[0] == "UsePrevCasting") { UsePrevCasting = p.Length < 2 || p[1] == "1"; return; }
        if (p[0] == "HonorAllowMovementInfluence") { HonorAllowMovementInfluence = p.Length < 2 || p[1] == "1"; return; }
        var f = typeof(IvaKit.Measured).GetField(p[0]);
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
            var ad = Vec(e, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) c.Aim = V2.Norm(ad.Value); c.DmgStat = F(e, "Damage", c.DmgStat); c.Health = F(e, "Health", c.Health); c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.ShieldPrev = F(e, "Shield", c.ShieldPrev); c.CastingPrev = TypeRef(e, "CastingAbilityType");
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
        var ff = Ref(e, "FiredFrom"); if (ff.HasValue) p.State["FiredFrom"] = ff.Value;
        if (F(e, "IsDelayingBounce", 0) != 0) p.BeginBounceHold(st.Value, dir.Value);
        live[e] = new Live { E = e, Type = type.Name, P = p, Owner = champ };
    }
    static void ScoreFlight(Live l, RemovalRecord rem, ReplayTick t, Dictionary<EntityId, Char> chars)
    {
        var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target"); var tid = tf != null ? ParseId(tf.Value.ToString()) : null;
        bool isChar = tid.HasValue && chars.ContainsKey(tid.Value);
        bool range = rem.Fields.Any(f => f.Hash == RangeEndPayload || f.Name == "LastTargetHit");
        bool wall = rem.Fields.Any(f => f.Hash == ProjWallPayload);
        var pr = l.P.Removal;
        string kind = isChar && !l.P.Def.Piercing ? "hit" : range ? "rangeEnd" : wall ? "wall" : "other";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr); return; }
        bool ok;
        if (kind == "hit") ok = pr != null && pr.Millis == t.Ms && pr.Kind == RemovalKind.Hit && pr.Target == tid.Value;
        else if (kind == "rangeEnd") ok = pr != null && pr.Millis == t.Ms && (pr.Kind == RemovalKind.RangeEnd || pr.Kind == RemovalKind.Pierce);
        else ok = pr != null && pr.Millis == t.Ms && pr.Kind == RemovalKind.Wall;
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
        if (l.P.Def.Piercing)
        {
            var rec = new HashSet<EntityId>(List(l.E, "Targets").Where(chars.ContainsKey));
            var mine = new HashSet<EntityId>(l.P.PierceHits.Where(chars.ContainsKey));
            Check(l.Type, "pierce:list", rec.SetEquals(mine), "t" + t.Number + " recorded [" + string.Join(",", rec) + "] component [" + string.Join(",", mine) + "]");
        }
    }

    // ------------------------------------------------------------ comparison
    static readonly HashSet<string> NotKitSpawns = new HashSet<string>(StringComparer.Ordinal) { "JetPack", "FlameThrowerChannel", "MachineGunChannel", "TractorBeam", "TractorBeamMoving",
        "BoomstickRecharge", "BoomstickRapidFireRecharge", "UTurnRecastBuff", "Zap", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> iva, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, IvaData D, Dictionary<EntityState, Live> live,
        HashSet<int> kitTypes, HashSet<int> kitAbilities, Dictionary<EntityState, KitEffect> wallRule)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }

        foreach (var a in iva)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), hl = F(c.E, "Healing", 0);
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Healing = hl; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, dh = hl - c.Healing;
            var mine = c.Pending.Concat(effects.Where(kv => kv.Value.Source == a)).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.Dummy; };
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            foreach (var g in mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target)).GroupBy(kv => kv.Value.Target))
            {
                Char dc = chars[g.Key]; double drop = dc.Health - F(dc.E, "Health", dc.Health); double want = g.Sum(kv => kv.Value.Amount);
                var causes = g.Select(kv => kv.Key).Distinct().ToList();
                Check(causes.Count == 1 ? causes[0] : "(mixed)", "damage(dummy health)", Math.Abs(drop - want) < 0.01, "t" + t.Number + " dummy drop " + drop + " predicted " + want);
            }
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < StatTol, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount.ToString("0.##") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe);
            }
            var heals = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).ToList();
            if (c.E.Has("Healing") && (heals.Count > 0 || dh > 0.001))
            {
                var hc = heals.Select(kv => kv.Key).Distinct().ToList();
                Check(hc.Count == 0 ? "(none predicted)" : hc.Count == 1 ? hc[0] : "(mixed)", "healing(stat)", Math.Abs(dh - heals.Sum(kv => kv.Value.Amount)) < StatTol, "t" + t.Number + " dHealing " + dh.ToString("0.##") + " predicted " + heals.Sum(kv => kv.Value.Amount));
            }
            c.Damage = dmg; c.Energy = en; c.Healing = hl;
        }
        // shields: target Shield rise vs predicted grant
        foreach (var g in effects.Where(x => x.Value.Kind == KitEffectKind.Shield).GroupBy(x => x.Value.Target))
        {
            Char tc; if (!chars.TryGetValue(g.Key, out tc) || double.IsNaN(tc.ShieldPrev)) continue;
            double ds = F(tc.E, "Shield", tc.ShieldPrev) - tc.ShieldPrev, grant = g.Sum(kv => kv.Value.Amount);
            if (!tc.Visible) { T.Add("(not visible to the recorder)|" + g.First().Key + " shield", true); continue; }
            Check(g.First().Key, "shield", Math.Abs(ds - grant) < StatTol, "t" + t.Number + " dShield " + ds.ToString("0.##") + " predicted +" + grant);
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
            if (ef.Note != null && ef.Note.StartsWith("TazerDebuff (target casting ")) { int ca; int.TryParse(ef.Note.Substring(28).TrimEnd(')'), out ca); T.Add("(research) tazer stun when casting|" + Name(cat, ca), m != null); }
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.ApplyBuff && ef.Note == "Slow" && m.Has("SlowFactor")) Check(kv.Key, "slowFactor:" + bname, Math.Abs(F(m, "SlowFactor", -1) - ef.Amount) < 0.006, "t" + t.Number + " recorded " + F(m, "SlowFactor", -1) + " predicted " + ef.Amount);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition"); Char tk;
                if (tp.HasValue && chars.TryGetValue(ef.Target, out tk))
                {
                    var p0 = CurrentPos(tk);
                    double err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount);
                    var inp = Vec(tk.E, "InputDirection") ?? default(Vector2); float ms = (float)F(tk.E, "MovementSpeed", 0);
                    RetailType src; LastCauseType.TryGetValue(ef.Cause, out src);
                    var spec = src != null ? KnockbackRules.For(src) : null;
                    RetailType kbt; bool influence = spec != null && spec.MoveFactor != 0 && !(HonorAllowMovementInfluence && cat.TryGet(ef.TypeId, out kbt) && kbt.HasConst("AllowMovementInfluence") && !kbt.Bool("AllowMovementInfluence"));
                    if (influence && V2.Len(inp) > 0.5f && KnockbackRules.UseInputInfluence)
                    {
                        var u = V2.Norm(inp); var sp2 = new KnockbackSpec { CanCastAbilities = spec.CanCastAbilities, Influence = spec.Influence };
                        float k = sp2.InputOffset(ms, ef.Amount, ef.Duration); err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount + u * k);
                    }
                    Measure(kv.Key + (ef.Note != null ? " " + ef.Note : "") + " " + bname + " TargetPosition error (m)", err);
                    if (V2.Len(inp) >= 0.5f) { var off = tp.Value - (p0 + ef.Direction * ef.Amount); var u0 = V2.Norm(inp); float along = V2.Dot(off, u0); Measure(kv.Key + " input offset along input (m)", along); Measure(kv.Key + " input offset across input (m)", V2.Len(off - u0 * along)); Measure(kv.Key + " input offset along / MovementSpeed (s)", along / Math.Max(0.1f, ms)); }
                    if (V2.Len(inp) < 0.5f) { Measure(kv.Key + (ef.Note != null ? " " + ef.Note : "") + " |TP-P0| - predicted, no input (m)", V2.Dist(tp.Value, p0) - ef.Amount); Measure(kv.Key + (ef.Note != null ? " " + ef.Note : "") + " direction error, no input (deg)", Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(V2.Norm(tp.Value - p0), ef.Direction)))) * 180 / Math.PI); }
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " " + bname + (ef.Note != null ? " (" + ef.Note + ")" : "") + " err " + err.ToString("0.00") + " |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00") + " predicted " + ef.Amount.ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || NotKitSpawns.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType");
            if (!kitTypes.Contains(e.TypeId) && !kitAbilities.Contains(ab)) continue;   // not Iva's kit (equipment, blessings, mounts)
            RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn + " dur " + F(e, "Duration", -1));
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);
        // research: Jet Pack oil contact distances (owner - target) at the recorded oil spawn tick
        foreach (var e in spawnedBuffs)
        {
            if (e.TypeId != D.OilDebuff.Id || TypeRef(e, "AbilityType") != D.JetPackAbility) continue;
            Char oc, tc; if (!chars.TryGetValue(owned[Id(e)], out oc) || !chars.TryGetValue(Ref(e, "Target") ?? default(EntityId), out tc) || !tc.Visible) continue;
            Measure("JetPack oil: dist post-move at spawn tick (m)", V2.Dist(CurrentPos(oc), CurrentPos(tc)));
            Measure("JetPack oil: dist pre-move at spawn tick (m)", V2.Dist(oc.Pos, tc.Pos));
            if (oc.HasPrev && tc.HasPrev) Measure("JetPack oil: dist pre-move previous tick (m)", V2.Dist(oc.PrevPos, tc.PrevPos));
            Measure("JetPack oil: target pre-move to owner move segment this tick (m)", SegDist(tc.Pos, oc.Pos, CurrentPos(oc)));
            Measure("JetPack oil: target post-move to owner move segment this tick (m)", SegDist(CurrentPos(tc), oc.Pos, CurrentPos(oc)));
            if (oc.HasPrev) Measure("JetPack oil: target pre-move to owner move segment previous tick (m)", SegDist(tc.Pos, oc.PrevPos, oc.Pos));
            Measure("JetPack oil: target radius (m)", tc.Radius);
            Live jl = live.Values.FirstOrDefault(x => x.O != null && x.Type == "JetPack" && x.O.Owner == owned[Id(e)]);
            if (jl != null) Measure("JetPack oil: jet age at oil (ticks)", Math.Round((t.Ms - jl.O.SpawnMillis) / 34.0));
        }

        // spawns (Conductor bounce)
        var usedSpawn = new HashSet<EntityState>(); var hiddenSpawn = new HashSet<int>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Spawn))
        {
            if (!visible(kv.Value.Source) || !visible(kv.Value.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " spawn", true); hiddenSpawn.Add(kv.Value.TypeId); continue; }
            var m = spawnedOwned.FirstOrDefault(e => !usedSpawn.Contains(e) && e.TypeId == kv.Value.TypeId && owned[Id(e)] == kv.Value.Source);
            Check(kv.Key, "spawn:" + Name(cat, kv.Value.TypeId), m != null, "t" + t.Number + " predicted " + Name(cat, kv.Value.TypeId) + " " + kv.Value.Note + " toward " + kv.Value.Target);
            if (m == null) continue; usedSpawn.Add(m);
            if (kv.Value.Payload != null && kv.Value.Payload.Has("FiredFrom")) Check(kv.Key, "spawn:FiredFrom", Ref(m, "FiredFrom") == (EntityId)kv.Value.Payload["FiredFrom"], "t" + t.Number + " recorded FiredFrom " + Ref(m, "FiredFrom") + " predicted " + kv.Value.Payload["FiredFrom"]);
            Bounces[m] = kv.Value;
        }
        foreach (var e in spawnedOwned)
        {
            if (e.TypeId != D.ConductorTazerProjectileSecond.Id) continue;
            if (hiddenSpawn.Contains(e.TypeId) && !usedSpawn.Contains(e)) continue;
            if (!visible(owned[Id(e)]) || !visible(Ref(e, "FiredFrom") ?? default(EntityId))) continue;
            Check("recall:spawn ConductorTazerProjectileSecond", "explained", usedSpawn.Contains(e), "t" + t.Number + " recorded bounce from " + Ref(e, "FiredFrom") + " not predicted");
        }
        // bounce direction: the released leg's Direction vs the predicted direction to the chosen target
        foreach (var e in t.Updated)
        {
            KitEffect be; if (!Bounces.TryGetValue(e, out be) || !e.Has("IsDelayingBounce") || F(e, "IsDelayingBounce", 1) != 0) continue;
            var rd = Vec(e, "Direction"); Bounces.Remove(e);
            if (!rd.HasValue) continue;
            Char tc; Vector2 tp = chars.TryGetValue(be.Target, out tc) ? CurrentPos(tc) : be.Position + be.Direction;
            var sp = Vec(e, "StartPosition") ?? be.Position;
            double ang = Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(V2.Norm(rd.Value), V2.Norm(tp - sp))))) * 180 / Math.PI;
            Measure("Conductor bounce direction vs chosen target at release (deg)", ang);
            Check("ConductorTazerProjectile", "bounce:directionWithin10deg", ang <= 10, "t" + t.Number + " angle " + ang.ToString("0.0"));
        }

        // consumption: predicted RemoveBuff vs recorded removal
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            if (!visible(kv.Value.Target)) continue;
            bool rec = removedBy.Keys.Any(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec, "t" + t.Number + " predicted consume of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target + " (" + kv.Value.Note + ")");
        }
        foreach (var kv in removedBy)
        {
            var e = kv.Key; if (e.TypeId != D.OilDebuff.Id && e.TypeId != D.OilBlasterBuff.Id) continue;
            EntityId champ; if (!owned.TryGetValue(Id(e), out champ)) continue;
            if (kv.Value.Record.Fields.Any(f => f.Name == "Duration" || f.Hash == ReplacedPayload) || kv.Value.Record.Fields.Count >= 3) continue;   // Duration / replaced / host sweep (round end: 4-field payload)
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Char hc; if (chars.TryGetValue(Ref(e, "Target") ?? default(EntityId), out hc) && (hc.Dead || F(hc.E, "Health", 1) <= 0)) continue;
            bool pred = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveBuff && x.Value.TypeId == e.TypeId && x.Value.Target == Ref(e, "Target"));
            Check("recall:consume " + e.TypeName, "explained", pred, "t" + t.Number + " recorded removal of " + e.TypeName + " on " + Ref(e, "Target") + " payload [" + string.Join(",", kv.Value.Record.Fields.Select(f => f.Name ?? f.Hash.ToString())) + "]");
        }
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ReduceCooldown)) T.Add("(cooldown, not on the wire)|" + kv.Key + " " + kv.Value.Note, true);
    }
    static Dictionary<EntityState, KitEffect> Bounces;
    /// <summary>Per tick: character -> AbilityType of an object it owns that spawned this tick (released cast).</summary>
    static Dictionary<EntityId, int> ReleasedNow = new Dictionary<EntityId, int>();
    static double SegDist(Vector2 p, Vector2 a, Vector2 b) { var ab = b - a; float l2 = V2.Dot(ab, ab); float u = l2 > 1e-9f ? Math.Max(0, Math.Min(1, V2.Dot(p - a, ab) / l2)) : 0; return V2.Dist(p, a + ab * u); }
    /// <summary>Gate host rule: skip the KnockbackRules input influence when the knockback type declares AllowMovementInfluence=False (Knockback 39 does).
    /// Measured on Rocket knockbacks: false (the offset along the target's input is 0.50 m median, perpendicular 0.007 m, as KnockbackRules predicts).</summary>
    static bool HonorAllowMovementInfluence = false;

    // --trace <replay>:<fromTick>-<toTick>: per-tick research timeline (stat deltas, owned spawns/removals, melee hits, predictions).
    static string TraceRec; static int TraceFrom, TraceTo;
    static void Trace(Ctx ctx, ReplayTick t, HashSet<EntityId> iva, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat)
    {
        var sb = new StringBuilder("T" + t.Number + " ms" + t.Ms);
        foreach (var a in iva) { Char c; if (!chars.TryGetValue(a, out c)) continue; double dd = F(c.E, "Damage", 0) - c.Damage, de = F(c.E, "Energy", 0) - c.Energy; if (Math.Abs(dd) > 1e-3 || Math.Abs(de) > 1e-3) sb.Append(" [" + a + " dDmg " + dd.ToString("0.##") + " dEn " + de.ToString("0.##") + "]"); }
        foreach (var c in chars.Values) { if (double.IsNaN(c.Health)) continue; double dh = F(c.E, "Health", c.Health) - c.Health; if (Math.Abs(dh) > 1e-3) sb.Append(" hp" + c.Id + (iva.Contains(c.Id) ? "*" : "") + "/T" + c.Team + "=" + dh.ToString("0.##")); }
        foreach (var e in spawnedOwned) sb.Append(" +" + e.TypeName + Id(e) + (Ref(e, "Target") != null ? "->" + Ref(e, "Target") : "") + (e.Has("Duration") ? " d" + F(e, "Duration", 0) : ""));
        foreach (var kv in removedBy) { EntityId ch; if (owned.TryGetValue(Id(kv.Key), out ch)) sb.Append(" -" + kv.Key.TypeName + Id(kv.Key) + "(" + string.Join(",", kv.Value.Record.Fields.Select(f => (f.Name ?? f.Hash.ToString()))) + ")"); }
        foreach (var e in t.Spawned.Concat(t.Updated)) { EntityId ch; if (owned.TryGetValue(Id(e), out ch) && (e.Has("TargetsHit") || e.Has("Targets"))) { var h = List(e, e.Has("TargetsHit") ? "TargetsHit" : "Targets"); if (h.Count > 0) sb.Append(" " + e.TypeName + Id(e) + "hits{" + string.Join(",", h) + "}"); } }
        string cause = "?"; foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } sb.Append(" P:" + cause + ":" + e.Kind + (e.TypeId != 0 ? ":" + Name(cat, e.TypeId) : "") + (e.Amount != 0 ? ":" + e.Amount : "") + "->" + e.Target); }
        foreach (var a in iva) { Char c; if (chars.TryGetValue(a, out c) && c.HasPos) { sb.Append(" pos" + a + "=" + c.Pos.X.ToString("0.00") + "," + c.Pos.Y.ToString("0.00")); foreach (var o in chars.Values) if (o.Team != c.Team && o.HasPos) sb.Append(" d" + o.Id + "=" + V2.Dist(o.Pos, c.Pos).ToString("0.00") + (o.Visible ? "" : "H")); } }
        Out.WriteLine(sb.ToString());
    }

    const double StatTol = 0.101;
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"BoomstickProjectile","Projectile","script","4-pellet fan (BoomstickFireHelper Count 4 / Angle 12, not on the wire); flight = Projectile (consumed by the first hit); Damage 4 + EnergyGain 2 per pellet","BoomstickProjectile"},
        new[]{"RocketLauncher","Projectile","script","flight = Projectile; direct Damage 26 (+Boom 4) + EnergyGain 9 (once) + Knockback 1 m / 0.25 s along the flight (KnockbackRules input influence applies); other enemies within AreaRadius 1.8 (+body) of the impact take AoEDamage 12 (+Boom 4) + the knockback away from the impact; the ring also fires at range end / wall; an oiled target is ignited; HeavyRocket slows","RocketLauncher"},
        new[]{"FlameThrowerChannel","Effects","script","channel ticks (TickCount 10 over Duration 2.25, TickOnImpact, first tick spawn+1): enemies in the cone Range 5 (+body), half-angle Angle/2 = 7.5 deg (+body) along the synced channel Direction take Damage 5; an oiled target is ignited","FlameThrowerChannel"},
        new[]{"BurningOilDebuff","Effects","script","Ticks buff on the ignited target (owner Iva): TickCount 3 at (k+1) x 3/3 s, Damage 8 per tick","BurningOilDebuff;recall:BurningOilDebuff"},
        new[]{"OilDebuff","Effects","exception","oil mark (Duration OilDuration 3.5 + Gunge 1.5) applied by JetPack / OilBlaster scripts; ignition (Rocket, Flamethrower, IgnitingSpark Tazer) applies BurningOilDebuff and removes it (consume rows on the igniting objects)","recall:OilDebuff;recall:consume OilDebuff"},
        new[]{"JetPack","Movement","script","TravelBuff leap = Movement; enemies whose post-move centre comes within Radius 0.8 of Iva's post-move pose during the flight get OilDebuff (partial: airborne poses are stale in the recordings); landing: RocketBoosters Haste 0.3 / 2 s, OilBlaster rite OilBlasterBuff 2.5 s","JetPack"},
        new[]{"OilBlaster","Strikes","script","OilBlaster rite: the Boomstick cast while OilBlasterBuff lives fires OilBlaster (area melee cone Radius 6 / Angle 25; hit list = TargetsHit); OilDebuff per enemy; the buff is consumed on spawn","OilBlaster;recall:OilBlasterBuff;recall:consume OilBlasterBuff"},
        new[]{"ConductorTazerProjectile","Projectile","script","Conductor rite Tazer: bouncing flight; enemy hit: EnergyGain 7 + TazerSpellBlock 0.5 s, or TazerDebuff 1.2 s at once when the target's cast ends on the hit tick; no Slow (data SlowFactor 0.15 unused); first hit bounces (ConductorTazerProjectileSecond from the target, BounceDelay 0.33 hold) to the nearest other enemy within BounceTargetingRange 4; IgnitingSpark ignites oil","ConductorTazerProjectile;recall:spawn ConductorTazerProjectileSecond"},
        new[]{"ConductorTazerProjectileSecond","Projectile","script","bounce leg (same script, no further bounce); flight held BounceDelay then released toward the chosen target","ConductorTazerProjectileSecond"},
        new[]{"TazerProjectile","Projectile","script","base Tazer (same script, MaximumHits 1: no bounce); not cast in the v409 recordings","TazerProjectile"},
        new[]{"TazerSpellBlock","Effects","script","CastTriggeredEffect: while it lives, the holder's ability release gives TazerDebuff 1.2 s and ends the block (generic rule scripted on Iva's type; trigger condition partial)","TazerSpellBlock;recall:TazerSpellBlock;recall:TazerDebuff"},
        new[]{"TazerDebuff","Effects","script","stun buff; IgnitingSpark rite: Damage 8 to the holder when it lands (TazerDebuff.UpgradeIgnitingSpark)","TazerDebuff"},
        new[]{"ConcussionShot","Projectile","script","EX Tazer: Damage 10 + Incapacitate 2.7 s; not cast in the v409 recordings","ConcussionShot"},
        new[]{"TractorBeam","Effects","script","beam channel (Duration 2); from spawn+1 the first enemy along Length 8 (Radius 0.4 + body) gets TractorBuff (one live at a time); the pull is Movement","TractorBeam;recall:TractorBuff"},
        new[]{"Zap","Effects","script","shield buff on the cast target (SingleTarget pick = Cast pipeline): Shield ShieldAmount 28 (+DurableShield 12 self / 16 ally)","Zap"},
        new[]{"MachineGunProjectile","Projectile","script","ultimate bullets (spawned by MachineGunChannel ticks, replay seed): piercing; Damage 8 x (1-DamageReduction 0.5)^k for the k-th pierced enemy","MachineGunProjectile"},
        new[]{"MachineGunChannel","Cast","exception","channel (InitialEnergyCost 25 + EnergyCost 75, TickCount 20 on TickCurve) spawning MachineGunProjectile; spawn timing not scripted (bullets come from the replay seed)",""},
    };
    static readonly string[][] RiteTable = {
        new[]{"GungeUpgrade","script","OilDebuff +BonusDuration 1.5 (recorded Duration 5 = 3.5 + 1.5)"},
        new[]{"OilBlindUpgrade","exception","oiled targets' sight range x GungeSightRangeFactor 0.75 (vision, not on the kit wire)"},
        new[]{"UTurnUpgrade","generic","UTurnRecastBuff recast (Cast pipeline RecastBuff)"},
        new[]{"RocketBoostersUpgrade","script","JetPack landing: RocketBoostersBuff (Haste, RocketBoostersFactor 0.3) for RocketBoostersDuration 2 (79/79)"},
        new[]{"OilBlasterUpgrade","script","JetPack landing grants OilBlasterBuff; the next Boomstick fires OilBlaster and consumes it"},
        new[]{"HeavyRocketUpgrade","script","Rocket SlowDebuff SlowDuration 1.5 direct / SlowDurationMinor 0.7 area (v410 confirmed: GradualSlow 3/3 + duration 3/3)"},
        new[]{"BoomUpgrade","script","Rocket +BonusDamage 4 on the direct hit and on the AoE ring"},
        new[]{"StockpileNewUpgrade","generic","Rocket charges (Cast pipeline AbilityWithCharges)"},
        new[]{"BlastShieldUpgradeEngi","exception","Zap end knockback (BlastShieldRadius 2.5, knockback 2.8 / 0.3): not modelled, not seen"},
        new[]{"HyperspeedUpgrade","generic","Boomstick ammo / rapid-fire swap (Cast pipeline)"},
        new[]{"DurableShieldNewUpgrade","script","Zap shield +12 self / +16 ally"},
        new[]{"ConductorUpgrade","generic","ability swap TazerAbility -> ConductorTazerAbility (Rites engine); TazerScript bounce"},
        new[]{"IgnitingSparkUpgrade","script","Tazer hit ignites oil; TazerDebuff landing deals Damage 8"},
        new[]{"EMPUpgrade","exception","Tazer dispel (EMPDispelRadius 2.3): not modelled"},
        new[]{"TractorPulseUpgrade","exception","Tractor end stun BuffType 34 for 0.7 s: not modelled"},
        new[]{"AllSystemsOperationalUpgrade","exception","Machine Gun mixes OilBlasterMachineGun / Rocket projectiles: not modelled; v410 seen once (OilBlasterMachineGun during a Machine Gun channel)"},
        new[]{"FlipTheSwitchUpgrade","generic","ability swap to TractorBeamMovingAbility (Rites engine); TractorBeamScript covers TractorBeamMoving (v410 6/6 TractorBuff)"},
    };

    static readonly List<string> Findings = new List<string> {
        "Iva's retail folder is Characters\\Engineer (champion type Engineer 842211418 = roster ledger Iva id). No v410 recording has an Engineer; evidence = the 3 v409 recordings with an Engineer (installed ClientReplays), decoded with dataserver/data/v409; constants from the v410 catalog.",
        "Synced projectile Range = constant Range - SpawnOffset.y (Boomstick 6.8-0.6 = 6.2, Conductor 10-1 = 9, ConductorSecond 7.5-1 = 6.5, MachineGun 13.5-0.9 = 12.6, Rocket 9).",
        "Rocket: the AoE ring (AoEDamage 12 within AreaRadius 1.8 + body) excludes the direct target and also fires at range end / wall; Boom BonusDamage 4 applies to both the direct hit (30) and the ring (16); EnergyGain 9 once per rocket (per-target energy: 94.16% vs 94.65% kit table). Knockback 1 m / 0.25 s: TargetPosition matches P0 + dir x 1 + the KnockbackRules input offset (0.50 m along the target's input, 0.007 m across) although Knockback 39 declares AllowMovementInfluence=False (honouring it: 92.94% vs 94.65%).",
        "Flamethrower: first tick on spawn+1 (TickOnImpact clock with the spawn tick skipped: 93.4% vs 94.65% kit table); cone half-angle = Angle/2 (Angle as half-angle: 120/128 vs 123/127 flame checks).",
        "Burning Oil: Damage 8 per tick, 3 ticks at 1, 2, 3 s (Damage/TickCount: 92.27% vs 94.65%). Ignition removes the OilDebuff on the same tick (keeping it: 93.62%).",
        "Conductor Tazer: no Slow spawn on any hit although the type declares SlowFactor 0.15 / SlowDuration 1.2 (TazerSlow on: 93.15%). The hit applies TazerSpellBlock 0.5 s; when the target's cast ends on the hit tick (CastingAbilityType set on the previous tick, cleared after this tick) it applies TazerDebuff 1.2 s instead (19/19 + 6/6; previous-tick casting alone: 19/30; release-only: 0/1). Bounce target = nearest other enemy within BounceTargetingRange 4 (15/15, released direction 0.2 deg median from the target).",
        "IgnitingSpark: the 8 damage is dealt when TazerDebuff lands (43/43), not on the Tazer hit (on-hit: 93.86% vs 94.65%); the hit ignites an oiled target (11/11).",
        "Jet Pack: RocketBoosters Haste and OilBlasterBuff are granted on the landing (removal) tick (OilBlasterBuff at the jump: 90.49%). Oil: recorded oil spawns land at owner-target distances 0.89 m median (post-move, p90 1.35, max 1.47); centre distance <= Radius 0.8 at post-move poses is the best simple rule (17/38 predictions, 49/110 recorded oil explained); + body radius 28/77 with a 1-tick lag; landing-only: 0 extra hits, 80/158 oil rows. Iva's synced position is often frozen while airborne (e.g. 240402 t7731-7746), so the path is unknown to the gate.",
        "Tractor Beam: TractorBuff lands on spawn+1 on the first enemy along the beam (9/9).",
        "Zap: Shield 28 (+DurableShield 12 self / 16 ally) on the holder (77/81; the misses are shield rises absorbed by damage on the same tick).",
        "Machine Gun: per pierced enemy Damage 8 x 0.5^k (no falloff: 94.39% vs 94.65%).",
        "TazerSpellBlock trigger: 33 TazerDebuff spawns after the hit tick stay unexplained; holder ability release (owned spawn with AbilityType) explains 1/7 predictions, cast end 0/15, casting 0/15. The block ends with an empty payload on the trigger tick.",
        "Not Iva's kit (excluded from recall): EffectEventSpell (presentation), arena equipment buffs, mounts. Early-match energy rises with no visible pellets (shots at practice targets out of the recorder's relevance) are counted as '(none predicted)'.",
    };
    static readonly string[] LibraryRequests = {
        "KitApi (IKitWorld): cast state per character: CastingAbilityType before and after this tick's cast update (cast ended / released this tick) and the ability released this tick. Iva's Tazer hit rule and the TazerSpellBlock trigger need it; today the kit exposes IvaKit.CastingAbility / CastingAbilityNow / ReleasedAbility hooks that the gate fills (MatchSim would need to fill them too). Jade's DisablingShot uses the same kind of hook.",
        "Effects: CastTriggeredEffect (TazerSpellBlock, SpellBlock, SpellBlockersDelight) is a generic buff rule (holder casts -> CastTriggeredBuff, block removed); its trigger condition is not settled on the v409 evidence (see findings). It is scripted on Iva's TazerSpellBlock until Effects owns it.",
        "Movement/KnockbackRules: Knockback 39 declares AllowMovementInfluence=False, yet Rocket knockbacks follow the KnockbackRules input offset; hosts must not suppress the influence on that flag (the Jade gate does: worth re-checking its ExplosiveShells 0.26 m median error).",
        "Projectile: piercing projectiles sync their pierce list in the Targets state (the host should write it from Projectile.PierceHits); BouncingProjectile legs need the host to pick the bounce target (the kit emits a Spawn with FiredFrom and the direction; Projectile.BeginBounceHold + SetBounceLeg take it).",
        "Movement: TravelBuff contact effects (Jet Pack oil) need the airborne owner pose per tick; the recordings freeze Iva's position while airborne, so the oil contact rule is only partly measurable.",
        "Cast: MachineGunChannel bullet timing (TickCount 20 on TickCurve f67f60e6...) and the Boomstick 4-pellet fan (BoomstickFireHelper) are cast-pipeline spawns; the gate takes both from the replay seed.",
    };
    static readonly Dictionary<string, string> Alternatives = new Dictionary<string, string> {
        { "baseline", "kit table 4749/5011 (94.77%) with the defaults; the alternative rates below were measured before the TazerDebuff row (43 checks, 43 pass) joined the table, on the basis 4706/4968 (94.73%)" },
        { "FlameHalfAngle=1", "94.65% (flame 120/128)" }, { "FlameSkipSpawnTick=0", "93.40%" }, { "RocketExplodesAtEnd=0", "94.42% (Rocket 497/500, fewer checks, 96 fewer passes)" },
        { "RocketAreaKnockback=0", "94.57%" }, { "RocketAreaOnOthers=0", "94.05%" }, { "BoomOnArea=0", "94.59%" }, { "RocketEnergyPerTarget=1", "94.16%" },
        { "MachineGunFalloff=0", "94.39%" }, { "IgniteConsumesOil=0", "93.62%" }, { "BurnDamagePerTick=0", "92.27%" },
        { "JetOilAlongPath=0 (landing only)", "94.65% (JetPack 356/357, OilDebuff 80/158)" }, { "JetOilBodyRadius=1", "93.48%" }, { "JetOilBodyRadius=1 + JetOilLagTicks=1", "JetPack oil 28/77, recorded oil explained 60/110" },
        { "OilBlasterBuffOnLanding=0", "90.49%" }, { "TazerSlow=1", "93.15%" }, { "SparkDamageOnStun=0", "93.86%" }, { "TractorSkipSpawnTick=0", "94.51%" },
        { "HitTrigger=0 (previous-tick casting)", "94.03% (TazerDebuff 19/30)" }, { "HitTrigger=2 (release)", "93.57%" }, { "BlockTrigger=1 / 0", "94.45% (block trigger 0/15)" },
        { "gate HonorAllowMovementInfluence=1", "92.94% (Rocket knockback within 0.35 m 2/87)" }, { "gate UsePrevCasting=0", "93.07%" },
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat, int nFiles)
    {
        var table = new List<object>();
        int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var keys = T.C.Keys.Where(k => prefixes.Any(p => k.StartsWith(p + "|", StringComparison.Ordinal))).ToList();
            GateEvidence.Row(keys);
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            int[] cv; Coverage.TryGetValue(row[0], out cv);
            string status = n == 0 ? (row[2] == "script" ? "scripted, no v409 checks" : row[2] + ", no v409 checks") : 100.0 * p2 / n >= 95 ? row[2] == "script" ? "scripted, gated" : row[2] + ", gated" : row[2] == "script" ? "scripted, partial" : row[2] + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "spawnsSeen", cv != null ? cv[0] : 0 }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(26) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        var listed = new HashSet<string>(KitTable.Select(r => r[0]).Concat(RiteTable.Select(r => r[0])));
        var others = cat.Types.Where(x => x.Path != null && x.Path.StartsWith(IvaData.Folder, StringComparison.Ordinal) && !listed.Contains(x.Name)).OrderBy(x => x.Name)
            .Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "Engineer" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : x.Name.EndsWith("AimPreview") ? "presentation (client aim preview)" : x.Name == "BoomstickFireHelper" ? "exception (cast helper, not on the wire; pellets come from the replay seed)" : x.Name.EndsWith("Recharge") ? "generic (Cast pipeline RechargeBuff ammo)" : x.Name == "UTurnRecastBuff" ? "generic (Cast pipeline RecastBuff)" : x.Name == "ZapSingleTarget" ? "generic (Cast pipeline SingleTarget; not on the wire)" : x.Name == "OilBlasterMachineGun" ? "script (OilBlasterScript; AllSystemsOperational, not seen)" : x.Name == "TractorBuff" ? "exception (pull = Movement; application scored on TractorBeam)" : x.Name == "OilBlasterBuff" ? "exception (empower buff; scored on JetPack / OilBlaster)" : x.Name == "TractorBeamMoving" ? "script (TractorBeamScript; FlipTheSwitch, not seen)" : "unclassified" } }).ToList();
        var rites = RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] } }).ToList();
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = IvaKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(IvaKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var cov = Coverage.ToDictionary(kv => kv.Key, kv => (object)new Dictionary<string, object> { { "spawned", kv.Value[0] }, { "scripted", kv.Value[1] } });
        var report = new Dictionary<string, object> {
            { "scope", "Iva kit scripts (dataserver/Kits/Iva; retail folder Characters\\Engineer, champion type Engineer 842211418) replay-seeded against the v409 recordings with an Engineer (no v410 evidence exists), decoded with the v409 schema (dataserver/data/v409). Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; pierce hits use the synced Targets list; melee hits use the recorded TargetsHit list." },
            { "summary", new Dictionary<string, object> { { "byVersion", GateEvidence.Summary() }, { "recordings", nFiles }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "coverage", cov }, { "replays", replays }, { "measuredSwitches", measured }, { "switchAlternatives", Alternatives }, { "kitTable", table }, { "riteTable", rites }, { "otherObjects", others }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes; '(cooldown, not on the wire)' counts cooldown reductions. recall:* rows count recorded Iva-owned kit spawns explained by a prediction on the same tick." } };
        Out.WriteLine(GateEvidence.Line());
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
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
