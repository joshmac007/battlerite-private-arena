// OldurGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...]
// Replay-seeded gate for the Oldur kit scripts (Kits/Oldur/OldurKit.cs) on every v409 recording with a Herald (Oldur; retail folder
// Characters\Herald). No v410 recording has one; v409 gameplay is identical (outputs/Data host - v409 round trip.json), so the replays are
// decoded with the v409 schema (dataserver/data/v409: NetworkStructure.bin + Gameplay.go.bin) while constants come from the v410 catalog.
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Oldur-owned object a script drives
// (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like MatchSim would, and compares the
// emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Oldur vs his Damage stat rise (dummy targets: dummy Health drop)
//   heal     : predicted effective heals (min(amount, MaxRecoveryHealth - Health)) vs his Support stat rise
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX spend are skipped)
//   buffs    : predicted ApplyBuff (target, type) vs recorded Oldur-owned buff spawns on that target this tick (+ Duration)
//   knockback: predicted Knockback vs recorded spawn (type, Duration exact, TargetPosition distance)
//   consume  : predicted RemoveBuff vs recorded removal of that buff type on the target this tick
//   recall   : recorded Oldur-owned buff spawns explained by a prediction on the same tick
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
// Hit inputs: projectile hits = recorded removal Target; area / landing / path hits are computed by the scripts from mirrored poses.
// Report: outputs/Data host - Oldur kit gate.json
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
using DataHost.Kits.Oldur;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class OldurGate
{
    static TextWriter Out;
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, ConsumedPayload = 624547840, RangeEndPayload = -1913042087;
    const string Champion = "Herald";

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
        if (!pass && detail != null) { detail = Rec + " " + detail; List<string> l; if (!Fails.TryGetValue(obj + "|" + check, out l)) Fails[obj + "|" + check] = l = new List<string>(); if (l.Count < 40 && l.Count(x => x.StartsWith(Rec, StringComparison.Ordinal)) < 4) l.Add(detail); }
    }
    static readonly SortedDictionary<string, List<double>> Dist = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
    static void Measure(string k, double v) { List<double> l; if (!Dist.TryGetValue(k, out l)) Dist[k] = l = new List<double>(); l.Add(v); }

    // ------------------------------------------------------------ mirrors
    sealed class Char
    {
        public EntityState E; public EntityId Id; public int Team; public float Radius = 0.5f;
        public Vector2 Pos; public bool HasPos;
        public double Health = double.NaN, MaxRecovery = double.NaN, Energy, Damage, Support, DmgStat = double.NaN; public bool HaveStats;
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
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Projectile P; public EntityId Owner; public bool Foreign;
    }

    static List<string> FindReplays(string root, NetworkSchema schema, string[] only)
    {
        var files = new List<string>();
        foreach (var dir in new[] { Path.Combine(root, @"Battlerite\ClientReplays"), Path.Combine(root, @"Old\409\ClientReplays") })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.GetFiles(dir, "*.clientreplay").OrderBy(x => x))
            {
                if (files.Any(x => Path.GetFileName(x) == Path.GetFileName(f))) continue;
                if (only != null && !only.Any(r => Path.GetFileName(f).Contains(r))) continue;
                var h = ReplayReader.ReadHeader(f); if (h.GameplayVersion != 409) continue;
                if (h.ChampionIds != null && h.ChampionIds.Length > 0 && !h.ChampionIds.Contains(1908945514)) continue;
                files.Add(f);
            }
        }
        return files;
    }

    static int Run(string[] args, string root)
    {
        string[] only = null;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") only = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string here = AppDomain.CurrentDomain.BaseDirectory;
        string repo = Path.GetFullPath(Path.Combine(here, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Oldur kit gate.json");

        string v409 = Path.GetFullPath(Path.Combine(here, @"..\data\v409"));
        var schema = NetworkSchema.LoadClient(v409, new NetworkSchemaOptions { GameplayVersion = 409 });
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        OldurKit.Install(cat);
        var D = OldurKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(OldurData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var replayInfo = new List<object>();

        foreach (var file in FindReplays(root, schema, only))
        {
            var hdr = ReplayReader.ReadHeader(file); Rec = Path.GetFileName(file).Substring(0, 13);
            MapGeometry map = null;
            try { map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12"); map.SetCollision(MapGeometry.SpawnBlock, false); } catch { map = null; }
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, schema).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, schema);
            var chars = new Dictionary<EntityId, Char>(); var olds = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            int ticks = 0, objects = 0; var allOld = new HashSet<EntityId>();
            foreach (var t in w.Ticks())
            {
                ticks++;
                ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                foreach (var e in t.Spawned)
                    if (e.Has("Health") && e.Has("MaxHealth"))
                    {
                        RetailState rs; var ct = cat.Get(e.TypeId);
                        var c = new Char { E = e, Id = Id(e), Dummy = e.TypeName == "ArenaDummy", Radius = ct != null && ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                        if (e.TypeName == Champion) { olds.Add(c.Id); allOld.Add(c.Id); }
                    }
                foreach (var r in t.Removed) if (r.Final != null) { var rid = new EntityId(r.Record.Index, r.Record.Generation); chars.Remove(rid); olds.Remove(rid); }
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                if (olds.Count == 0 && live.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !olds.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { if (it.Type == GameValueType.None) continue; var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                foreach (var f in olds) { Char fc; if (chars.TryGetValue(f, out fc)) { var ad = Vec(fc.E, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) ctx.Aim[f] = V2.Norm(ad.Value); } }

                // --- observations this tick
                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    if (o == null) continue;
                    EntityId champ;
                    if (olds.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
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
                    var type = cat.Get(e.TypeId); if (type == null) continue;
                    var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    bool foreign = !kitTypes.Contains(e.TypeId) && ProjectileDef.IsProjectileFamily(type) && e.Has("StartPosition");
                    if (ProjectileDef.IsProjectileFamily(type) && (kitTypes.Contains(e.TypeId) || foreign)) StartFlight(e, type, champ, t.Ms, live, foreign);
                    if (s == null || !kitTypes.Contains(e.TypeId)) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++; CauseType[ko.Id] = type;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts: projectile flights + recorded hits
                foreach (var l in live.Values.ToList()) if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    if (l.P != null && !l.Foreign) ScoreFlight(l, rem, t, chars);
                    if (l.P == null) continue;
                    var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target");
                    if (tf == null) continue;
                    var tid = ParseId(tf.Value.ToString()); var view = ctx.Views.FirstOrDefault(v => tid.HasValue && v.Id == tid.Value);
                    if (!tid.HasValue || view.Id != tid.Value) continue;
                    if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
                    else if (l.Foreign && view.Team != (int)F(l.E, "Team", -1))
                    {
                        // TimeBender reflection: an enemy projectile re-owned by Oldur hits with its own constants (generic HitVocabulary)
                        var ko = new KitObject { Type = cat.Get(l.E.TypeId), Id = Id(l.E), Owner = l.Owner, Team = (int)F(l.E, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(l.E, "AbilityType"), State = new StateBag() };
                        ctx.Effects.Add(new KitEffect { Kind = (KitEffectKind)(-1), Cause = ko.Id, Note = "(reflected projectile)" });
                        var hv = HitVocabulary.From(ko.Type);
                        if (hv.Damage > 0) ctx.Effects.Add(new KitEffect { Kind = KitEffectKind.Damage, Source = l.Owner, Target = view.Id, Amount = hv.Damage, Cause = ko.Id, Note = l.Type });
                    }
                }
                // host duty: RejuvenateBuff.BonusHealing accumulates the healing its holder receives (Renew); here = the holder's Health rises
                foreach (var l in live.Values) if (l.O != null && l.O.Type.Id == D.RejuvenateBuff.Id)
                {
                    Char hc; if (!chars.TryGetValue(l.O.Target, out hc) || double.IsNaN(hc.Health)) continue;
                    double rise = F(hc.E, "Health", hc.Health) - hc.Health; if (rise > 0) l.O.State["BonusHealing"] = l.O.State.Float("BonusHealing") + (float)rise;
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
                        string why = Why(rem);
                        Measure("removal reason " + l.Type + " " + why, 1);
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, olds, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
            Out.WriteLine(Rec + ": Herald " + allOld.Count + " entities, ticks " + ticks + " scripted objects " + objects);
            if (allOld.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "folder", Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))) }, { "map", hdr.Map }, { "mapGeometry", map != null }, { "herald", allOld.Count }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    static string Why(RemovalRecord rem)
    {
        if (rem.Fields.Any(f => f.Hash == WallPayload)) return KitRemoveReason.Wall;
        if (rem.Fields.Any(f => f.Name == "Interrupted")) return KitRemoveReason.Interrupted;
        if (rem.Fields.Any(f => f.Hash == ReplacedPayload)) return KitRemoveReason.Replaced;
        if (rem.Fields.Any(f => f.Hash == ConsumedPayload)) return KitRemoveReason.Consumed;
        if (rem.Fields.Any(f => f.Name == "Duration")) return KitRemoveReason.Duration;
        if (rem.Fields.Any(f => f.Name == "LastTick")) return KitRemoveReason.LastTick;
        if (rem.Fields.Any(f => f.Name == "Target")) return KitRemoveReason.Hit;
        if (rem.Fields.Any(f => f.Hash == RangeEndPayload)) return KitRemoveReason.RangeEnd;
        if (rem.Fields.Count == 0) return KitRemoveReason.Expired;
        return "Other:" + string.Join("+", rem.Fields.Select(f => f.Name ?? f.Hash.ToString()));
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        var f = typeof(OldurKit.Measured).GetField(p[0]);
        if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    static readonly Dictionary<EntityId, RetailType> CauseType = new Dictionary<EntityId, RetailType>();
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
            var m = e.Movement; if (m != null && m.HasPosition) { c.Pos = m.Position; c.HasPos = true; }
            else { var fp = Vec(e, "Position"); if (fp.HasValue) { c.Pos = fp.Value; c.HasPos = true; } }
            c.DmgStat = F(e, "Damage", c.DmgStat); c.Health = F(e, "Health", c.Health); c.MaxRecovery = F(e, "MaxRecoveryHealth", F(e, "MaxHealth", c.MaxRecovery));
            c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.Dead = F(e, "IsDead", 0) != 0 || F(e, "Health", 1) <= 0; c.UnHitable = F(e, "IsUnHitable", 0) != 0;
        }
    }

    // ------------------------------------------------------------ flights (Projectile component, replay seed)
    static void StartFlight(EntityState e, RetailType type, EntityId champ, int ms, Dictionary<EntityState, Live> live, bool foreign)
    {
        var st = Vec(e, "StartPosition"); var dir = Vec(e, "Direction"); double range = F(e, "Range", double.NaN);
        if (!st.HasValue || !dir.HasValue || double.IsNaN(range)) return;
        var def = ProjectileDef.For(type);
        var p = Projectile.FromSynced(def, Id(e), champ, (int)F(e, "Team", 0), st.Value, dir.Value, (float)range, ms);
        live[e] = new Live { E = e, Type = type.Name, P = p, Owner = champ, Foreign = foreign };
    }
    static void ScoreFlight(Live l, RemovalRecord rem, ReplayTick t, Dictionary<EntityId, Char> chars)
    {
        var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target"); var tid = tf != null ? ParseId(tf.Value.ToString()) : null;
        bool isChar = tid.HasValue && chars.ContainsKey(tid.Value);
        bool range = rem.Fields.Any(f => f.Hash == RangeEndPayload);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : "other";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : pr.Kind == RemovalKind.RangeEnd);
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // ------------------------------------------------------------ comparison
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) { "ShiftingSands", "TimeBenderBuff", "TimeBenderRecastBuff", "TemporalStrikeDash", "TemporalStrikeMeleeChannel", "TimeTravelFly",
        "SandStruckRecastBuff", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell", "GriefPreventerAlternate", "VoiceOverEffectEvent" };
    const double Quant = 0.101;

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> olds, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, OldurData D, Dictionary<EntityState, Live> live)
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

        foreach (var a in olds)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sup = F(c.E, "Support", 0);
            var mineNow = effList.Where(x => x.kv.Value.Source == a || (x.kv.Value.Kind == KitEffectKind.Energy && x.kv.Value.Target == a)).Select(x =>
            {
                var ef = x.kv.Value; if (ef.Kind == KitEffectKind.Heal) ef.Amount = (float)healEff[x.i];
                if (ef.Kind == KitEffectKind.Energy && ef.Note != null && ef.Note.StartsWith("ScaleByHealed") && ef.Duration > 0)
                {
                    var src = ef;
                    var heal = effList.FirstOrDefault(h => h.kv.Value.Kind == KitEffectKind.Heal && h.kv.Value.Cause == src.Cause && h.kv.Value.Target == src.Subject);
                    double healed = heal != null ? healEff[heal.i] : 0;
                    ef.Amount = (float)(ef.Amount * healed / ef.Duration);
                }
                return new KeyValuePair<string, KitEffect>(x.kv.Key, ef);
            }).ToList();
            // ":cap": the scaled energy of one object is capped at its EnergyGain (once per cast)
            foreach (var g in mineNow.Select((kv, i) => new { kv, i }).Where(z => z.kv.Value.Kind == KitEffectKind.Energy && z.kv.Value.Note == "ScaleByHealed:cap").GroupBy(z => z.kv.Value.Cause).ToList())
            {
                var first = g.First(); var cap = effects.First(z => z.Value.Kind == KitEffectKind.Energy && z.Value.Cause == g.Key && z.Value.Note == "ScaleByHealed:cap").Value.Amount;
                double sum = Math.Min(cap, g.Sum(z => z.kv.Value.Amount));
                foreach (var z in g) { var ef = z.kv.Value; ef.Amount = z == first ? (float)sum : 0; mineNow[z.i] = new KeyValuePair<string, KitEffect>(z.kv.Key, ef); }
            }
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Support = sup; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, dsu = sup - c.Support;
            var mine = c.Pending.Concat(mineNow).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            foreach (var g in mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target)).GroupBy(kv => kv.Value.Target))
            {
                Char dc = chars[g.Key]; double drop = dc.Health - F(dc.E, "Health", dc.Health); double want = g.Sum(kv => kv.Value.Amount);
                var causes = g.Select(kv => kv.Key).Distinct().ToList();
                Check(causes.Count == 1 ? causes[0] : "(mixed)", "damage(dummy health)", Math.Abs(drop - want) < 0.01 || (F(dc.E, "Health", 1) <= 0 && drop <= want), "t" + t.Number + " dummy drop " + drop + " predicted " + want);
            }
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " " + a + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + "->" + kv.Value.Target + ":" + kv.Value.Amount.ToString("0.###") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                // Energy is synced as a whole number while the server keeps fractions (recast 2.5): a fractional prediction passes within 0.5
                bool frac = Math.Abs(pe - Math.Round(pe)) > 0.01;
                Check(ek, "energy", Math.Abs(de - pe) < 0.01 || frac && Math.Abs(de - pe) <= 0.51,"t" + t.Number + " " + a + " dEnergy " + de.ToString("0.##") + " predicted " + pe + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key + ":" + kv.Value.Amount)) + "]");
            }
            double ph = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Sum(kv => kv.Value.Amount);
            if (mine.Any(kv => kv.Value.Kind == KitEffectKind.Heal && kv.Value.Amount > 0) || dsu > 0.001)
            {
                var hc = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal && kv.Value.Amount > 0).Select(kv => kv.Key).Distinct().ToList();
                string hk = hc.Count == 0 ? "(none predicted)" : hc.Count == 1 ? hc[0] : "(mixed)";
                Check(hk, "heal(support)", Math.Abs(dsu - ph) < Quant, "t" + t.Number + " " + a + " dSupport " + dsu.ToString("0.###") + " predicted " + ph.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Key + "->" + kv.Value.Target + ":" + kv.Value.Amount.ToString("0.###") + "(" + kv.Value.Note + ")")) + "]");
            }
            c.Damage = dmg; c.Energy = en; c.Support = sup;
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
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + "(" + CharType(chars, ef.Target) + ")" + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition"); Char tk;
                if (tp.HasValue && chars.TryGetValue(ef.Target, out tk))
                {
                    var p0 = CurrentPos(tk);
                    double err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount);
                    Measure(kv.Key + " " + bname + (ef.Note != null ? "(" + ef.Note + ")" : "") + " TargetPosition error (m)", err);
                    Measure(kv.Key + " |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    RetailType srcT; KnockbackSpec spec = null;
                    if (CauseType.TryGetValue(ef.Cause, out srcT)) spec = ef.Note == "SandStorm" ? KnockbackRules.For(D.SandStormBuff) : KnockbackRules.For(srcT);
                    var inp = Vec(tk.E, "InputDirection") ?? default(Vector2); float msp = (float)F(tk.E, "MovementSpeed", 0);
                    if (spec != null && V2.Len(inp) > 0.5f && KnockbackRules.UseInputInfluence)
                    {
                        float k = spec.InputOffset(msp, ef.Amount, ef.Duration);
                        err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount + V2.Norm(inp) * k);
                    }
                    Measure(kv.Key + " " + bname + " TargetPosition error with input influence (m)", err);
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " " + bname + " err " + err.ToString("0.00") + " |TP-P0| " + V2.Dist(tp.Value, p0).ToString("0.00") + " predicted range " + ef.Amount);
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || CastObjects.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + "(" + CharType(chars, Ref(e, "Target") ?? default(EntityId)) + ") ability " + abn);
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // consumption: predicted RemoveBuff vs recorded removal
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            var rec = removedBy.FirstOrDefault(r => r.Key.TypeId == kv.Value.TypeId && Ref(r.Key, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec.Key != null, "t" + t.Number + " predicted consume of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
            if (rec.Key != null) Measure("consume payload " + Name(cat, kv.Value.TypeId) + " " + Why(rec.Value.Record), 1);
        }
        foreach (var kv in removedBy)
        {
            var e = kv.Key; if (e.TypeId != D.SandsOfTimeBuff.Id) continue;
            EntityId champ; if (!owned.TryGetValue(Id(e), out champ)) continue;
            if (Why(kv.Value.Record) != KitRemoveReason.Consumed) continue;
            bool pred = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveBuff && x.Value.TypeId == e.TypeId && x.Value.Target == Ref(e, "Target"));
            Check("recall:consume " + e.TypeName, "explained", pred, "t" + t.Number + " recorded consumption of " + e.TypeName + " on " + Ref(e, "Target"));
        }
    }
    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"SandsOfTime","Projectile","script","flight = Projectile; enemy hit Damage 10 + EnergyGain 7 + SandsOfTimeBuff; SandStorm shot +6, knockback 0.7/0.15, GradualSlow 1","SandsOfTime"},
        new[]{"ChronoBolt","Projectile","script","EX flight = Projectile; Damage 18, knockback 1.75/0.35 along Direction, consumes SandsOfTimeBuff (detonation)","ChronoBolt"},
        new[]{"SandsOfTimeBuff","Effects","script","debuff 3.5 s; detonates for Damage 10 on Duration end or consumption; EarthBomb/SharedFate","SandsOfTimeBuff;recall:SandsOfTimeBuff;recall:consume SandsOfTimeBuff"},
        new[]{"RejuvenatingSands","Projectile","script","AOEProjectile landing (removal tick) at TargetPosition: allies in Radius 1.3 heal 12 + RejuvenateBuff; EnergyGain 6","RejuvenatingSands"},
        new[]{"RejuvenateBuff","Effects","script","heal Healing 6 at Duration end","RejuvenateBuff;recall:RejuvenateBuff"},
        new[]{"Quicksand","Strikes","script","Throw landing (removal tick) Radius 2: Damage 18 + EnergyGain 5, GradualSlow 1 s, consumes SandsOfTimeBuff","Quicksand"},
        new[]{"QuicksandRecast","Strikes","script","SandStruck recast: Radius 1.8, same + SandsOfTimeBuff","QuicksandRecast"},
        new[]{"ShiftingSands","Movement","script","TravelBuff; contacts once (owner post-move pose within Radius 1): allies Healing 12 + EnergyGain 4 x healed/12; enemies holding SandsOfTimeBuff: consumed (detonates); Damage 8 / Slow constants unused (measured); contact tick open","ShiftingSands"},
        new[]{"StoneGlass","Strikes","script","PBAoE at Position Radius 1.8: knockback 1.5/0.2 from centre + StoneGlassDebuff 1 s","StoneGlass"},
        new[]{"StoneGlassDebuff","Effects","script","Petrify 2.7 s at Duration end","StoneGlassDebuff;recall:StoneGlassDebuff;recall:Petrify"},
        new[]{"TemporalStrikeMeleeChannel","Strikes","script","at ImpactDelay: Radius 1.8 at owner+Direction*2: Damage 16, knockback 2/0.25, SandsOfTimeBuff, GradualSlow 1 s","TemporalStrikeMeleeChannel"},
        new[]{"TimeTravelFly","Movement","script","ultimate TravelBuff; landing Radius 2.2: Stun 2 s","TimeTravelFly"},
        new[]{"TimeBenderBuff","Effects","exception","DirectionalShield + DirectHitCounter: reflected projectiles become Oldur-owned (generic HitVocabulary on their recorded hits); melee counter knockback 5/0.4; recast stores RecastObjectAbility (TimeBenderSpellObject -> CurveProjectile copies) - not scripted","(reflected projectile);recall:TimeBenderBuff;recall:Knockback"},
        new[]{"ChronofluxArea","Strikes","exception","EX TimeBender area (ChronofluxThrow -> area): ChronofluxGravity slow ramp on characters and projectiles (DeaccCurve) - not scripted","recall:ChronofluxGravity"},
        new[]{"GradualSlow/Slow (applied)","Effects","generic","applications scored on the applier rows","recall:GradualSlow;recall:Slow"},
    };
    static readonly List<string> Findings = new List<string> {
        "Oldur's retail folder is Characters\\Herald (champion type Herald 1908945514, ledger id). No v410 recording has a Herald; the 7 installed v409 recordings with one (240124-081552 is a 3v3 Herald mirror with 18 Herald entities over its rounds; 240403, 240724, 240725, 250714, 250728, 250811) are decoded with dataserver/data/v409 (Old\\409 has no extra Herald recordings). Constants come from the v410 catalog (gameplay identical).",
        "Sands of Time: enemy hit = Damage 10 + EnergyGain 7 + SandsOfTimeBuff (3.5 s). A hit on a target already holding the same owner's SandsOfTimeBuff spawns no new buff (MaxPerOwnerOnTarget 1, the live one is kept). Shots carrying SandStorm (synced state) add SandStormBuff BonusDamage 6, knockback 0.7/0.15 and GradualSlow 1 s.",
        "SandsOfTimeBuff detonates for its Damage 10 when it ends by Duration (payload Duration) and when it is consumed (payload 624547840: Chrono Bolt, Quicksand, Shifting Sands). SharedFate: the detonation deals Damage + BonusDamage 2 = 12 to the holder and to every enemy within SharedFateRadius 2.3 (+SpellCollisionRadius). EarthBomb's BonusDamage 4 is NOT added to the detonation (predicting it fails 100%); where EarthBomb applies is open.",
        "Chrono Bolt (EX): Damage 18, knockback 1.75/0.35 along its Direction, consumes the target's SandsOfTimeBuff (15/15) which then detonates.",
        "Rejuvenating Sands lands on its removal tick (spawn + 3 ticks minimum, LifeTime synced): allies within Radius 1.3 (+SpellCollisionRadius, Oldur included) heal HealAmount 12 and get RejuvenateBuff unless they hold this owner's live one; EnergyGain 6 scales with the effective heal (6 x healed/12, 0 on a full-health ally) and is capped at 6 per cast (no cap: lower). RejuvenateBuff heals Healing 6 when it ends by Duration (no periodic healing).",
        "Dehydration (rite): heals on a character holding a SandsOfTimeBuff of a Dehydration owner are reduced by 25% (Rejuvenating Sands heals 9); the removed 3 points appear as Damage stat of that owner (not predicted, '(none predicted)|damage' 3.0 rows in 240124).",
        "Quicksand lands on its removal tick (TimeUntilHit 0.95 s, spawn + 29 ticks): enemies within Radius 2 (+SpellCollisionRadius) take Damage 18 + EnergyGain 5 and GradualSlow 1 s; a live SandsOfTimeBuff is consumed (detonates). SandTomb rite: Immobilize 1 s replaces GradualSlow on every target. SandStruck recast (QuicksandRecast, Radius 1.8) deals half Damage (9) and half EnergyGain (2.5) per target, applies SandsOfTimeBuff (BuffType2) and consumes nothing.",
        "Stone Glass strikes on the first tick after its spawn, centred at Position (= owner) + Direction x Offset 2 with Radius 1.8 (+SpellCollisionRadius): StoneGlassDebuff 1 s + knockback 1.5/0.2 along the cast Direction with KnockbackRules input influence (TargetPosition within 0.35 m 15/29 vs 7/29 centre->target; residual length rule open, |TargetPosition - P0| 0.96-1.92). StoneGlassDebuff ending by Duration petrifies (Petrify 2.7 s, 20/22).",
        "Time Travel stuns (Stun 2 s) enemies within Radius 2.2 of Oldur at PreWait 1.5 + Duration 0.5 (spawn + 60 ticks), not on the removal tick (+62).",
        "Temporal Strike channel hits at ImpactDelay 0.2 s: Radius 1.8 at owner + Direction x 2: Damage 16, knockback 2/0.25 owner -> target (10/13 within 0.35 m vs 3/13 along Direction), SandsOfTimeBuff, GradualSlow 1 s (damage 12/12).",
        "Shifting Sands deals no damage and applies no slow in any recording: enemies it passes lose a live SandsOfTimeBuff (consumed -> detonation); allies it passes heal 12 with EnergyGain 4 scaled by the heal. The tick of contact is 1-3 ticks later than the owner's synced pose reaching Radius 1 (rule open). With ChronoShift the cast also spawns ChronofluxAreaLesser at the start pose.",
        "Time Bender reflections: enemy projectiles re-owned by Oldur (Owner = Oldur, AbilityType TimeBenderRecastAbility) deal their own Damage (generic HitVocabulary on the recorded hit: 27/27). Time Bender melee counter knockbacks, Chronoflux areas / ChronofluxGravity, DrainShieldBuff, RecreateBuff and the recast curve projectiles are not scripted (recall rows).",
    };
    static readonly string[] LibraryRequests = {
        "KitApi/HOST-CONTRACT: document the Energy Note \"ScaleByHealed\" convention (Amount = EnergyGain, Duration = nominal heal, Subject = healed character; host scales by the effective heal of the same Cause on Subject this tick; \":cap\" caps the per-object total at Amount). Poloma and Oldur both rely on it; a first-class field (e.g. KitEffect.ScaleByHeal) would be cleaner.",
        "KitApi: a hook or host duty for healing received by a buff's holder (RejuvenateBuff.BonusHealing for Renew; heal-received ledgers). The gate approximates it from Health rises, which does not reproduce the retail values.",
        "KitApi/Effects: incoming-healing modifiers keyed on another owner's debuff (Dehydration: x0.75 heals on SandsOfTimeBuff holders, reduction credited to the debuff owner's Damage stat) belong in the Effects heal resolver rather than each healer script.",
        "Net/ReplayReader: a v409 data-root helper (NetworkSchema for data/v409 + replay discovery by header GameplayVersion) shared by gates; every v409 kit gate re-implements it.",
        "Movement/KnockbackRules: with input influence ChronoBolt TargetPositions are 0.04 m median off; StoneGlass (PBAoE, pushed along the cast Direction: 0.35 m median, p90 1.05) and the SandStorm shot knockback (0.33 m median) still miss a length/direction rule; KnockbackRules could carry PushFrom for PBAoE StoneGlass (OwnerAim) and TemporalStrikeMeleeChannel (OwnerToTarget).",
        "Build hygiene: bin/DataHost.Net.dll was missing at 17:45 (a build_net.ps1 run writes it non-atomically); restored from the identical 15:43 copy. build_net.ps1 should use build_common.ps1 Invoke-AtomicCsc.",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(';');
            var keys = T.C.Keys.Where(k => prefixes.Any(p => k.StartsWith(p + "|", StringComparison.Ordinal))).ToList();
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = n == 0 ? row[2] + ", no v409 checks" : 100.0 * p2 / n >= 95 ? row[2] + ", gated" : row[2] + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(26) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key + " " + kv.Value)));
        }
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = OldurKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(OldurKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Oldur kit scripts (dataserver/Kits/Oldur; retail folder Characters\\Herald) replay-seeded against every v409 recording with a Herald (decoded with dataserver/data/v409; constants from the v410 catalog). Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; projectile hits use the recorded removal Target; area hits are computed from mirrored poses." },
            { "summary", new Dictionary<string, object> { { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests } };
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        if (outPath != "-") File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in T.C) if (kv.Value[1] < kv.Value[0]) Out.WriteLine("chk " + kv.Key + " " + kv.Value[1] + "/" + kv.Value[0]);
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
