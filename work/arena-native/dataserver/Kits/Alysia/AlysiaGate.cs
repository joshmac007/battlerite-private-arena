// AlysiaGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...]
// Replay-seeded gate for the Alysia kit scripts (Kits/Alysia/AlysiaKit.cs) on every v410 recording with a FrostMage (only 261124-060238,
// 411 attributed releases). Same host model as LucieGate: the gate mirrors the recorded world tick by tick, creates a KitObject for every
// FrostMage-owned object a script drives (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved
// like MatchSim would, and compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : predicted Damage by Alysia vs her Damage stat rise; on dummies vs Health + Shield drop (Health only after an IceBreaker shatter)
//   energy   : predicted EnergyGain vs her Energy rise (ticks where Energy fell are skipped)
//   heal     : predicted effective heals vs her Support stat rise
//   shield   : predicted Shield (Frozen shell, Glacial Prism) vs the recipient's Shield rise
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, knockback TargetPosition) vs recorded FrostMage-owned buff spawns
//   meter    : predicted Chill meter vs the synced FrostFactor of every recorded FrostDebuff: on change ticks (scored) and every tick (reported)
//   removals : predicted RemoveSelf (meter thaw/freeze, area LastTick) vs recorded removals (both directions)
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded (Splinter, IceLance)
// Character poses: scripts see the previous tick's poses (pre-move); OnMoved/OnRemoved run after the tick's motion (post-move poses).
// Report: outputs/Data host - Alysia kit gate.json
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
using DataHost.Kits.Alysia;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class AlysiaGate
{
    static TextWriter Out;
    static readonly string[] V410 = { "261124-053721", "261124-055058", "261124-060238", "261126-032744", "260623-093850" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;   // Damage / Support stats are synced at 0.1 precision
    const int DispellerField = -1133438167, ShieldBroken = -194620140, PrismExpired = 1985281927;
    const double MeterTol = 0.005;

    static int Main(string[] args)
    {
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        System.Threading.Thread.CurrentThread.CurrentCulture = Inv;
        string root = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        RetailPaths.GameRoot = root; RetailBoot.Install(); RetailRuntime.Install(root);
        return Run(args, root);
    }

    // ------------------------------------------------------------ replay field helpers
    static EntityId? Ref(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; var m = IdRx.Match(v.ToString()); if (!m.Success || m.Groups[1].Value == "0") return null; return new EntityId(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)); }
    static EntityId? RefField(RemovalField f) { var m = IdRx.Match(f.Value.ToString()); if (!m.Success || m.Groups[1].Value == "0") return null; return new EntityId(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)); }
    static double F(EntityState e, string f, double def = double.NaN)
    {
        GameValue v; if (!e.TryGet(f, out v)) return def;
        try { switch (v.Type) { case GameValueType.Float: { float x = v; return x; } case GameValueType.Int: { int x = v; return x; } case GameValueType.Bool: { bool x = v; return x ? 1 : 0; } } } catch { }
        return def;
    }
    static Vector2? Vec(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return null; var m = VecRx.Match(v.ToString()); if (!m.Success) return null; return new Vector2(float.Parse(m.Groups[1].Value, Inv), float.Parse(m.Groups[2].Value, Inv)); }
    static int TypeRef(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v)) return 0; var m = NumRx.Match(v.ToString()); return m.Success ? int.Parse(m.Value) : 0; }
    static EntityId Id(EntityState e) { return new EntityId(e.Index, e.Generation); }
    static bool SeenField(EntityState e, string f) { int s = e.Schema.SlotOf(f); return s >= 0 && e.Seen[s]; }

    // ------------------------------------------------------------ tallies
    sealed class Tally
    {
        public readonly SortedDictionary<string, int[]> C = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        public void Add(string k, bool pass) { int[] c; if (!C.TryGetValue(k, out c)) C[k] = c = new int[2]; c[0]++; if (pass) c[1]++; }
        public object Json() { return C.ToDictionary(kv => kv.Key, kv => (object)new Dictionary<string, object> { { "n", kv.Value[0] }, { "pass", kv.Value[1] }, { "rate", Rate(kv.Value[1], kv.Value[0]) } }); }
    }
    static object Rate(int p, int n) { return n == 0 ? (object)null : Math.Round(100.0 * p / n, 2); }
    static readonly Tally T = new Tally(), Research = new Tally();
    static string Rec = "";
    static readonly Dictionary<string, List<string>> Fails = new Dictionary<string, List<string>>();
    static void Check(string obj, string check, bool pass, string detail = null)
    {
        T.Add(obj + "|" + check, pass);
        if (!pass && detail != null) { detail = Rec + " " + detail; List<string> l; if (!Fails.TryGetValue(obj + "|" + check, out l)) Fails[obj + "|" + check] = l = new List<string>(); if (l.Count < 12) l.Add(detail); }
    }
    static readonly SortedDictionary<string, List<double>> Dist = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
    static void Measure(string k, double v) { List<double> l; if (!Dist.TryGetValue(k, out l)) Dist[k] = l = new List<double>(); l.Add(v); }

    // ------------------------------------------------------------ mirrors
    sealed class Char
    {
        public EntityState E; public EntityId Id; public int Team; public float Radius = 0.5f;
        public Vector2 Pos, PrevPos; public bool HasPos, HasPrev;
        public double Health, MaxRecovery, Shield, Energy, Damage, Support; public bool HaveStats;
        public bool Dead, UnHitable, Dummy;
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
        public double LastRecordedFactor = double.NaN; public double LastPredicted = double.NaN;
    }

    static readonly HashSet<string> FlightTypes = new HashSet<string> { "Splinter", "IceLance", "FractalSplinter", "FractalSplinterSecond" };

    static int Run(string[] args, string root)
    {
        var replays = V410;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Alysia kit gate.json");

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        AlysiaKit.Install(cat);
        var D = AlysiaKit.Data;
        var frostTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(@"Characters\Frost", StringComparison.Ordinal)).Select(t => t.Id));
        var replayInfo = new List<object>();

        foreach (var rn in replays)
        {
            var file = Directory.GetFiles(RetailPaths.Replays, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn));
            if (file == null) { Out.WriteLine("missing " + rn); continue; }
            var hdr = ReplayReader.ReadHeader(file); Rec = rn;
            Frost.Reset();
            var map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12");
            map.SetCollision(MapGeometry.SpawnBlock, false);
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, NetworkSchema.Default).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, NetworkSchema.Default);
            var chars = new Dictionary<EntityId, Char>(); var alysia = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            int ticks = 0, objects = 0;
            foreach (var t in w.Ticks())
            {
                ticks++;
                ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                foreach (var e in t.Spawned)
                    if (e.Has("Health") && e.Has("MaxHealth"))
                    {
                        RetailState rs; var ct = cat.Get(e.TypeId);
                        var c = new Char { E = e, Id = Id(e), Dummy = e.TypeName == "ArenaDummy", Radius = ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                        if (e.TypeName == "FrostMage") alysia.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (alysia.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !alysia.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }

                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner");
                    if (o == null) continue;
                    EntityId champ;
                    if (alysia.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                foreach (var e in t.Updated) { Live lu; if (live.TryGetValue(e, out lu) && lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e); }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // research: Ice Lance hits on targets whose predicted meter is already full
                // 1. OnTick for objects live before this tick
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                // 2. new objects: OnSpawn + OnTick
                foreach (var e in spawnedOwned)
                {
                    var type = cat.Get(e.TypeId); var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (FlightTypes.Contains(type.Name) && frostTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live);
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts: projectile flights (component) and recorded projectile hits
                foreach (var l in live.Values.ToList()) if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    if (l.P != null) ScoreFlight(l, rem, t, chars);
                    if (l.O == null) continue;
                    var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target");
                    if (tf != null && l.P != null)
                    {
                        var tid = RefField(tf); var view = ctx.Views.FirstOrDefault(v => tid.HasValue && v.Id == tid.Value);
                        if (tid.HasValue && view.Id == tid.Value)
                        {
                            if (l.Type == "IceLance" && D.TakesDebuffs(view))
                            {
                                float before = Frost.Factor(ctx, view.Id); bool frozenNow = Frost.IsFrozen(view.Id);
                                bool recFrozen = t.Spawned.Any(x => x.TypeId == D.Frozen.Id && Ref(x, "Target") == view.Id);
                                Research.Add("IceLance hit: meter " + (frozenNow ? "frozen" : before >= D.MaxFrost - 1e-4 ? "full" : before > 0 ? "partial" : "none") + " -> recorded Frozen spawn " + recFrozen, true);
                            }
                            ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position);
                        }
                    }
                }
                // 4. post-move: OnMoved, then removals
                ctx.PostMove = true;
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    if (l.O != null)
                    {
                        var rem = kv.Value.Record; string why = rem.Fields.Any(f => f.Name == "Interrupted") ? "Interrupted" : rem.Fields.Any(f => f.Name == "LastTick") ? "LastTick" : rem.Fields.Any(f => f.Hash == ShieldBroken) ? "ShieldBroken" : rem.Fields.Any(f => f.Hash == PrismExpired) ? "Expired" : rem.Fields.Count == 0 ? "Expired" : "Other";
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                        if (l.Type == "Frozen" || l.Type == "GlacialPrism") Research.Add(l.Type + " end kind: " + why + " (" + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString())) + ")", true);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, alysia, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
                    var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0) };
                    buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                }
                Advance(chars, t);
            }
            Out.WriteLine(rn + ": FrostMage " + string.Join(",", alysia) + " ticks " + ticks + " scripted objects " + objects);
            if (alysia.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "frostMages", alysia.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        var f = typeof(AlysiaKit.Measured).GetField(p[0]); if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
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
            c.Health = F(e, "Health", c.Health); c.MaxRecovery = F(e, "MaxRecoveryHealth", F(e, "MaxHealth", c.MaxRecovery)); c.Shield = F(e, "Shield", 0);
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
    static void ScoreFlight(Live l, RemovalRecord rem, ReplayTick t, Dictionary<EntityId, Char> chars)
    {
        var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target"); var tid = tf != null ? RefField(tf) : null;
        bool isChar = tid.HasValue && chars.ContainsKey(tid.Value);
        bool range = rem.Fields.Any(f => f.Hash == -1913042087);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : "other";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr + " payload " + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString()))); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : pr.Kind == RemovalKind.RangeEnd);
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // ------------------------------------------------------------ comparison
    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> alysia, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, AlysiaData D, Dictionary<EntityState, Live> live)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.Dummy; };

        var healEff = new Dictionary<int, double>();
        foreach (var g in effects.Select((kv, i) => new { kv, i }).Where(x => x.kv.Value.Kind == KitEffectKind.Heal).GroupBy(x => x.kv.Value.Target))
        {
            Char tc; double room = chars.TryGetValue(g.Key, out tc) ? Math.Max(0, tc.MaxRecovery - tc.Health) : 1e9;
            foreach (var x in g) { double eff = Math.Min(room, x.kv.Value.Amount); room -= eff; healEff[x.i] = eff; }
        }
        var effList = effects.Select((kv, i) => new { kv, i }).ToList();
        var shattered = new HashSet<EntityId>(effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff && x.Value.TypeId == D.Frozen.Id).Select(x => x.Value.Target));

        // dummies: Health + Shield drop vs predicted damage (all sources of Alysia this tick)
        foreach (var g in effects.Where(kv => kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target)).GroupBy(kv => kv.Value.Target))
        {
            Char dc = chars[g.Key]; double hp = F(dc.E, "Health", dc.Health), sh = F(dc.E, "Shield", 0);
            double drop = dc.Health - hp + (shattered.Contains(g.Key) ? 0 : Math.Max(0, dc.Shield - sh)); double want = g.Sum(kv => kv.Value.Amount);
            if (dc.Dead) continue;
            var causes = g.Select(kv => kv.Key).Distinct().ToList();
            Check(causes.Count == 1 ? causes[0] : "(mixed)", "damage(dummy health+shield)", Math.Abs(drop - want) < 0.01 || (hp <= 0 && drop <= want + 0.01), "t" + t.Number + " dummy " + g.Key + " drop " + drop + " predicted " + want + " [" + string.Join(", ", g.Select(kv => kv.Key + ":" + kv.Value.Amount + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
        }

        foreach (var a in alysia)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sup = F(c.E, "Support", 0);
            var mineNow = effList.Where(x => x.kv.Value.Source == a).Select(x => { var ef = x.kv.Value; if (ef.Kind == KitEffectKind.Heal) ef.Amount = (float)healEff[x.i]; return new KeyValuePair<string, KitEffect>(x.kv.Key, ef); }).ToList();
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Support = sup; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, dsu = sup - c.Support;
            var mine = c.Pending.Concat(mineNow).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + "->" + CharType(chars, kv.Value.Target) + ":" + kv.Value.Amount.ToString("0.###") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe);
            }
            double ph = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Sum(kv => kv.Value.Amount);
            if (mine.Any(kv => kv.Value.Kind == KitEffectKind.Heal))
            {
                var hc = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Key).Distinct().ToList();
                bool prismLive = ctx.Buffs.Values.Any(l => l.Any(b => b.TypeId == D.GlacialPrism.Id && b.Owner == a));
                bool ok = Math.Abs(dsu - ph) < Quant || (prismLive && dsu >= ph - Quant);
                Check(hc.Count == 1 ? hc[0] : "(mixed)", "heal(support)", ok, "t" + t.Number + " dSupport " + dsu.ToString("0.###") + " predicted " + ph.ToString("0.###"));
            }
            c.Damage = dmg; c.Energy = en; c.Support = sup;
        }
        // shields on recipients (Frozen shell, Glacial Prism): total predicted per recipient vs Shield rise
        foreach (var g in effects.Where(x => x.Value.Kind == KitEffectKind.Shield).GroupBy(x => x.Value.Target))
        {
            Char tc; if (!chars.TryGetValue(g.Key, out tc)) continue;
            if (!tc.Visible) { T.Add("(not visible to the recorder)|shield", true); continue; }
            if (F(tc.E, "Health", 1) <= 0) { T.Add("(target died this tick)|shield", true); continue; }
            double sh = F(tc.E, "Shield", 0), ds = sh - tc.Shield, want = g.Sum(x => x.Value.Amount);
            var key = g.Select(x => x.Key).Distinct().Count() == 1 ? g.First().Key : "(mixed)";
            Measure(key + ": recipient Shield rise on the application tick - predicted", ds - want);
            Check(key, "shield:" + g.First().Value.Note, Math.Abs(ds - want) < 0.01 || Math.Abs(sh - want) < 0.01, "t" + t.Number + " " + CharType(chars, g.Key) + " dShield " + ds + " shield " + sh + " predicted +" + want);
        }

        // buffs: predicted ApplyBuff / Knockback vs recorded owned buff spawns
        var used = new HashSet<EntityState>();
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Source) || !visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            { Char dk; if (chars.TryGetValue(ef.Target, out dk) && F(dk.E, "Health", 1) <= 0) { T.Add("(target died this tick)|" + kv.Key + " buff", true); continue; } }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + "(" + CharType(chars, ef.Target) + ")" + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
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
                        var hit = new KnockbackHit { TargetPos = p0, OwnerPos = p0 - ef.Direction, SourceCenter = p0 - ef.Direction, SourceDirection = ef.Direction, OwnerAim = ef.Direction,
                            InputDirection = Vec(tk.E, "InputDirection") ?? default(Vector2), MovementSpeed = (float)F(tk.E, "MovementSpeed", 0) };
                        Vector2 kdir; float kdur; KnockbackRules.Plan(spec, hit, out want, out kdur, out kdir);
                    }
                    double err = V2.Dist(tp.Value, want); Measure(kv.Key + " knockback TargetPosition error (m)", err);
                    Measure(kv.Key + " knockback |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    Measure(kv.Key + " knockback angle push vs script dir (deg)", RetailGeometry.AngleDeg(tp.Value - p0, ef.Direction));
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00"));
                }
            }
        }
        // research: wall contact distance at recorded Arctic Wind knockbacks
        foreach (var e in spawnedBuffs.Where(x => x.TypeName == "Knockback"))
        {
            var tg = Ref(e, "Target"); Char tc; if (tg == null || !chars.TryGetValue(tg.Value, out tc)) continue;
            foreach (var l in live.Values.Where(l => l.O != null && l.Type.StartsWith("PolarBarrier")))
            {
                float age = l.O.AgeSeconds(t.Ms); var dir = V2.Norm(l.O.State.Vec("Direction"));
                float stop = l.O.Type.Single("StopAge", 99); var at = l.O.State.Vec("StartPosition") + dir * l.O.State.Float("Range", 7.5f) * Math.Min(age / stop, 1f);
                Measure("PolarBarrier: knockback target distance to wall centre, post-move (m)", V2.Dist(CurrentPos(tc), at));
                Measure("PolarBarrier: knockback target distance to wall centre, pre-move (m)", V2.Dist(tc.Pos, at));
                Measure("PolarBarrier: wall age at knockback (s)", age);
                Measure("PolarBarrier: |TargetPosition - target| (m)", V2.Dist(Vec(e, "TargetPosition") ?? CurrentPos(tc), CurrentPos(tc)));
                Measure("PolarBarrier: knockback angle vs wall direction (deg)", RetailGeometry.AngleDeg((Vec(e, "TargetPosition") ?? CurrentPos(tc)) - CurrentPos(tc), dir));
            }
        }
        // recall: recorded FrostMage-owned buff spawns nobody predicted (cast/travel objects excluded)
        var castObjects = new HashSet<string> { "Snowboard", "LastMinute", "SnowConeChannel", "IceBlock", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "EffectEventSpell" };
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e)) continue;
            var o = Ref(e, "Owner"); if (o == null) continue;
            int ab = TypeRef(e, "AbilityType");
            if (castObjects.Contains(e.TypeName) || e.TypeName == "GlacialPrism" && ab == D.PrismAbility) continue;
            if (!visible(o.Value) || !visible(Ref(e, "Target") ?? default(EntityId))) { T.Add("(not visible to the recorder)|recall " + e.TypeName, true); continue; }
            RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + "(" + CharType(chars, Ref(e, "Target") ?? default(EntityId)) + ") ability " + abn);
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // meter: predicted Chill vs synced FrostFactor of each live FrostDebuff
        foreach (var l in live.Values)
        {
            if (l.O == null || l.Type != "FrostDebuff" || l.O.Get("done", false) && !removedBy.ContainsKey(l.E)) continue;
            var meter = l.O.Get<FrostMeter>("meter", null); if (meter == null) continue;
            if (!SeenField(l.E, "FrostFactor") || !(t.Updated.Contains(l.E) || t.Spawned.Contains(l.E))) continue;
            double rec = F(l.E, "FrostFactor", double.NaN), pred = meter.Factor;
            if (double.IsNaN(rec)) continue;
            bool ok = Math.Abs(rec - pred) <= MeterTol;
            Research.Add("FrostDebuff meter (every synced tick, +-0.005)", ok);
            bool changed = double.IsNaN(l.LastRecordedFactor) || Math.Abs(rec - l.LastRecordedFactor) > 1e-6 || double.IsNaN(l.LastPredicted) || Math.Abs(pred - l.LastPredicted) > 1e-6;
            bool rose = !double.IsNaN(l.LastRecordedFactor) && rec > l.LastRecordedFactor + 1e-6 || double.IsNaN(l.LastRecordedFactor);
            if (changed && rose) Check("FrostDebuff", "meter:add(spawn/rise)", ok, "t" + t.Number + " target " + CharType(chars, l.O.Target) + " recorded " + rec.ToString("0.####") + " predicted " + pred.ToString("0.####") + " prev " + l.LastRecordedFactor.ToString("0.####"));
            else if (changed) Check("FrostDebuff", "meter:decay/clamp", ok, "t" + t.Number + " target " + CharType(chars, l.O.Target) + " recorded " + rec.ToString("0.####") + " predicted " + pred.ToString("0.####") + " prev " + l.LastRecordedFactor.ToString("0.####"));
            if (!ok) Measure("FrostDebuff meter error |recorded - predicted| on mismatching ticks", Math.Abs(rec - pred));
            l.LastRecordedFactor = rec; l.LastPredicted = pred;
        }

        // dispels: predicted RemoveBuff (IceBreaker) vs recorded removals this tick
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            var m = removedBy.Keys.FirstOrDefault(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "removeBuff:" + Name(cat, kv.Value.TypeId) + "(" + kv.Value.Note + ")", m != null, "t" + t.Number + " predicted removal of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
        }

        // removals: RemoveSelf vs recorded removal this tick, and recorded ends the script did not predict
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveSelf))
        {
            var rec = removedBy.Keys.FirstOrDefault(e => Id(e) == kv.Value.Target);
            Check(kv.Key, "removeSelf:" + kv.Value.Note, rec != null, "t" + t.Number + " predicted " + kv.Value.Note + " removal of " + kv.Value.Target + " not recorded this tick");
        }
        foreach (var kv in removedBy)
        {
            var e = kv.Key; var rem = kv.Value.Record;
            EntityId champ; if (!owned.TryGetValue(Id(e), out champ)) continue;
            var s = KitRegistry.Get(e.TypeId);
            bool scriptedEnd = s is FrostDebuffScript || s is ColdSnapAreaScript;
            if (!scriptedEnd) continue;
            if (rem.Fields.Any(f => f.Hash == DispellerField)) { T.Add("FrostDebuff (end kind)|target died / removed by target", true); continue; }
            bool predicted = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveSelf && x.Value.Target == Id(e));
            Check(e.TypeName, "endTickRecall", predicted, "t" + t.Number + " payload " + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString())) + (s is FrostDebuffScript ? " target " + CharType(chars, Ref(e, "Target") ?? default(EntityId)) : ""));
        }
    }

    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism (decision: script | promote | exception | generic)
        new[]{"FrostDebuff","Effects","script","Chill meter: FrostFactor += Frost on the hit tick (unclamped). The buff update runs before the tick's hits: a changed value (LastFrostFactor differs) is clamped to MaxFrost 1 and restarts the delay; otherwise decay FrostDecay 0.25/s * frame once FrostDecayDelay 0.5 s passed since the restart; ends at 0 (empty payload) or the tick after a freeze. Slow = MaxSlow 0.3 * SlowCurve(FrostFactor) (Effects fold)"},
        new[]{"Frozen","Effects","script","shared Buffs/Frozen: Duration + 20 shell from the applier; blocks chill; periodic/area damage bypasses the shell; ends on Duration, shell break, IceBreaker"},
        new[]{"Splinter","Projectile","script","Frost Bolt chain: generic flight; hit Damage 15 (+2 chilled) + EnergyGain 7; Frost 0.2 only on a chilled target"},
        new[]{"IceLance","Projectile","script","flight via ProjectileRules exception (consumed by first hit); hit Damage 22 (+6 chilled) + EnergyGain 8 + Frost 0.375; IceBreaker shatters Frozen"},
        new[]{"ColdSnapThrow","Strikes","script","Flash Freeze landing: Damage 18 + EnergyGain 5 per enemy in Radius 2.1; chilled -> Frozen 3 s / 20 shell (meter ends), else Frost 0.625; ArcticCloak prism (16) on allies"},
        new[]{"ColdSnapArea","Strikes","script","Snowstorm field: Ticks (k+1)*2.5/5 with look-ahead (the TeamArena pulse was one tick late): Damage 2 + chill 0.125 per enemy; LastTick on the 5th"},
        new[]{"GlacialPrism","Effects","script","shield on spawn: SingleTarget 24 / ArcticCloak 16 (+CrystallineLattice 14); burst on expiry or break: Frost 0.375 in Radius 2.5 (ArcticBlast 3 m + 14 dmg); FigureSkating haste is a modification on the prism (no GradualHaste spawn, 0/52)"},
        new[]{"Snowboard","Movement","script","TravelBuff motion = Movement; spawn+1: FrostFactor 0.375 chill on enemies within Radius 2.2 of the owner; FrostNova root/knockback unverified"},
        new[]{"SnowConeChannel","Effects","script","EX Flash Freeze channel: ticks k*1.2/6 from spawn+1; cone Range 6.2 half-angle 30: Damage 3 (bypasses the shell) + Frost 0.26 clamped to MaxFrost; a tick on a full meter freezes (StunDebuffType 3 s / 20 shell, meter removed the same tick)"},
        new[]{"Avalanche","(none)","script","ultimate: statue at Position + Direction*ForwardOffset; on the end tick (statue Duration 0.9) corridor Range 14 x Width 4: Damage 35 + Frozen 3 s / 20 shell"},
        new[]{"PolarBarrierProjectileAlt","Projectile","script","Arctic Wind wall (Living projectile): travels Range 7.5 over StopAge 0.5 s (not Speed 3.5; wall centre 0.95 m from knocked targets), first contact per enemy (SpellCollisionRadius 1 + body, from spawn+1, within CanHitDuration 0.9): Knockback 39 (0.3 s) along the wall direction; no chill recorded. Knockback distance (2.4 m observed vs MaxRange 3.5) and contact tick open"},
        new[]{"IceBlock","Effects","script","EX Glacial Prism: HealingPerTick 6 x5 over 2.8 s; expiry Frost 0.5 in Radius 2 (one sighting)"},
        new[]{"FractalSplinter","Projectile","script","Fractal rite Frost Bolt: DamageList/EnergyList by split, splits at +-Angle (no v410 evidence)"},
    };

    static readonly string[][] OtherObjects = {
        new[]{"SplinterAbility","Cast","generic, gated","cast gate (Frost Bolt chain via AbilityNext/AbilityResetTime 1.2); 265 Splinter releases"},
        new[]{"SplinterSecondAbility","Cast","generic, gated","AbilityNext chain back to SplinterAbility"},
        new[]{"IceLanceAbility","Cast","generic, gated","63 releases"},
        new[]{"ColdSnapAbility","Cast","generic, gated","48 releases; HANDOFF: windup exact 37/48, +1 tick 10"},
        new[]{"SnowboardAbility","Cast","generic, gated","26 releases"},
        new[]{"GlacialPrismAbility","Cast","generic","SingleTarget cast; 30+ GlacialPrism applications from the ability (shield checks)"},
        new[]{"GlacialPrismSingleTarget","Cast","generic","SingleTarget template: ApplyBuffType GlacialPrism on the chosen ally (CustomApplyCode: shield = ShieldAmount, applied by GlacialPrismScript)"},
        new[]{"AvalancheAbility","Cast","generic, gated","7 releases"},
        new[]{"SnowConeAbility","Cast","generic, gated","2 releases (EX of ColdSnap)"},
        new[]{"IceBlockAbility","Cast","generic","1 sighting"},
        new[]{"IceBlockSingleTarget","Cast","generic","SingleTarget: ApplyBuffType IceBlock"},
        new[]{"PolarBarrierAbilityAlt","Cast","generic","7 casts (PolarBarrierHelper -> PolarBarrierProjectileAlt)"},
        new[]{"PolarBarrierHelper","(none)","generic","server-only fan of Count CastObject at Angle (IceEncompassing: Count 3, CastObjectShort); not on the wire; its spawns are the recorded walls"},
        new[]{"AvalancheStatue","(none)","script (via Avalanche)","presentation + timing (Duration 0.9); removed with the Avalanche on the hit tick"},
        new[]{"SnowboardLauncher","(none)","no evidence","FrostNova/Permafrost destructible; never spawned in v410"},
        new[]{"PolarBarrier","Projectile","no evidence","PolarBarrierAbility base wall (Ability6 uses the Alt); not cast in v410"},
        new[]{"PolarBarrierProjectile","Projectile","script (variant), no evidence","PolarBarrierScript"},
        new[]{"PolarBarrierProjectileAltShorter","Projectile","script (variant), no evidence","PolarBarrierScript (IceEncompassing short walls)"},
        new[]{"CrystalGardenBlizzardThrow","Strikes","script (variant), no evidence","ColdSnapThrowScript (Blizzard slot swap, Radius 2.3)"},
        new[]{"CrystalGardenBlizzardArea","Strikes","script (variant), no evidence","ColdSnapAreaScript"},
        new[]{"LastMinute","Movement","script (variant), no evidence","SnowboardScript (LastMinuteAdjustment recast)"},
        new[]{"FractalSplinterSecond","Projectile","script (variant), no evidence","FractalSplinterScript"},
        new[]{"FractalBuff","Effects","generic, no evidence","Fractal empower buff"},
        new[]{"FrozenMuseBuff","Effects","generic, no evidence","NumFrozenTargets counter"},
    };

    static readonly string[] LibraryRequests = {
        "KitApi: cross-object state. The Chill meter is FrostDebuff.FrostFactor, but every Alysia hit object must read it (chilled bonus, freeze escalation) and add to it; KitApi has no way to read or write another object's state, so the kit keeps a static Frost.Meters registry keyed by target. Request: IKitContext.ObjectsOn(target, typeId) returning KitObject (or a typed StateBag handle) so scripts can read/modify a live buff's state.",
        "KitApi: KitEffectKind.ModifyState (Target = object id, Note = state name, Amount = delta) so a hit can add FrostFactor to an existing FrostDebuff without a static registry; MatchSim applies and syncs it.",
        "KitApi: ApplyBuff carries one Amount; Frozen needs both its ShieldAmount (20) and the Duration, which works, but FrostDebuff needs the initial FrostFactor (Amount) and Duration = MaxFrost: document that ApplyBuff.Amount seeds the buff's primary magnitude state (SlowFactor, ShieldAmount, FrostFactor).",
        "Effects/BuffSystem: FrostDebuff slow = MaxSlow * SlowCurve(FrostFactor) read every tick (curve SlowCurve on the buff row); EffectsGate lists FrostDebuff as UnknownSpeed. The kit exposes the meter; the speed fold needs a curve-driven slow modification.",
        "Effects/Damage: Frozen shell absorbs hit damage but buff/area periodic damage bypasses it (SnowCone ticks, ColdSnapArea pulses lower Health under a full 20 shell); DamageResolver needs a 'bypass shield' flag per source (Area/Buff ticks).",
        "Components/ProjectileRules: keep the IceLance exception (consumed by the first champion hit). PolarBarrierProjectileAlt is a Living projectile (Health, StopAge 0.5, CanHitDuration 0.9); its motion (StartPosition + Direction * Speed * min(age, StopAge)) and contacts are in the kit; a Living-projectile family rule would remove that.",
        "Strikes/Area: ColdSnapArea pulses follow the Ticks component ((k+1)*D/n with one-frame look-ahead, first pulse 14 ticks after the area spawn); the existing TeamArena host fires one tick late (it starts the clock at the previous step).",
        "KitApi: target vitals (Health) in CharacterView or IKitContext: a hit that kills its target applies no Frozen/debuff (Avalanche, ColdSnap kill ticks); scripts cannot tell today, the gate excludes those rows.",
        "KitApi/hosts: same-tick ordering. Hosts that create recorded or newly applied buff objects before the tick's hits make OnSpawn of the buff run before the script that applies it; the kit guards this (meter placeholder, FrozenState.ByScript), but MatchSim should define the order: buff objects spawned from KitEffects appear after all scripts of the tick ran.",
        "Build: DataHost.Kits.Alysia.dll compiles its own copy of Kits/KitApi.cs, as the Ashka/Lucie kits do; a host loading several kits needs KitApi in one shared assembly.",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        foreach (var row in KitTable)
        {
            var keys = T.C.Keys.Where(k => k.StartsWith(row[0] + "|", StringComparison.Ordinal)).ToList();
            int n = keys.Sum(k => T.C[k][0]), p = keys.Sum(k => T.C[k][1]);
            var checks = keys.ToDictionary(k => k.Substring(row[0].Length + 1), k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = n == 0 ? "no v410 checks" : 100.0 * p / n >= 95 ? "scripted, gated" : "scripted, partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p }, { "rate", Rate(p, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(26) + " " + (Rate(p, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key + " " + kv.Value)));
        }
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = AlysiaKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(AlysiaKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        Func<string, bool> scored = k => !k.StartsWith("(") && !k.Contains("(end kind)");
        int tn = T.C.Where(kv => scored(kv.Key)).Sum(kv => kv.Value[0]), tp = T.C.Where(kv => scored(kv.Key)).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Alysia kit scripts (dataserver/Kits/Alysia) replay-seeded against every v410 recording with a FrostMage (261124-060238 only: 411 attributed releases). Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; throws, travels and the Avalanche end on the recorded removal tick (their own landing/timing is the Strikes/Movement gates')." },
            { "replays", replays }, { "measuredSwitches", measured }, { "totals", new Dictionary<string, object> { { "checks", tn }, { "pass", tp }, { "rate", Rate(tp, tn) } } },
            { "kitTable", table }, { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "decision", r[2] }, { "evidence", r[3] } }).ToList() },
            { "checks", T.Json() }, { "research", Research.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "Rows '(not visible to the recorder)' are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes. recall:* rows count recorded FrostMage-owned buff spawns explained by a prediction on the same tick. 'research' rows (every-tick meter agreement, end kinds, Ice Lance escalation census) are not in the totals." } };
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"] + " n=" + kv.Value.Count);
        foreach (var kv in Research.C) Out.WriteLine("research " + kv.Key + ": " + kv.Value[1] + "/" + kv.Value[0]);
        foreach (var kv in T.C.Where(x => x.Key.StartsWith("(") || x.Key.StartsWith("recall"))) Out.WriteLine("row " + kv.Key + ": " + kv.Value[1] + "/" + kv.Value[0]);
        Out.WriteLine("total " + tp + "/" + tn + " (" + Rate(tp, tn) + "%)");
        Out.WriteLine("wrote " + outPath);
    }

    static readonly string[] Findings = {
        "Only 261124-060238 has a FrostMage in v410 (five champion entities over the rounds; Alysia + Paladin vs Astronomer + Igniter, plus a dummy warm-up).",
        "Chill meter = FrostDebuff.FrostFactor (synced, full float): +Frost on the hit tick without clamping (1.25 and 1.2 are synced), clamp to MaxFrost 1 on the next tick, linear decay FrostDecay 0.25/s * frame starting on the first tick at least FrostDecayDelay 0.5 s after the last add, removed (empty payload) when it reaches 0.",
        "Frost Bolt (Splinter) adds Frost 0.2 and BonusDamage 2 only to an already chilled target; Ice Lance always chills (0.375) and adds FrostDamageBonus 6 when chilled; Flash Freeze chills 0.625 or freezes a chilled target; Snowstorm pulses add DebuffFactor 0.125 and start a meter.",
        "Frozen is the shared Buffs/Frozen (Duration 3, shell 20 from DebuffShield/StunDebuffShield); it is applied by ColdSnapThrow on chilled targets, SnowCone when a tick fills the meter and Avalanche on every target in its corridor; Ice Lance never froze (A4 escalation census in 'research').",
        "Frozen shell absorbs hit damage (Frost Bolt 15 -> shell 20->5) but SnowCone ticks and Snowstorm pulses lower Health under a full shell.",
        "IceBreaker: an Ice Lance hit on a Frozen target removes the Frozen with an empty payload and deals its full damage to Health.",
        "Snowstorm pulses follow the Ticks component exactly ((k+1)*0.5 s with the one-frame look-ahead, LastTick on the 5th): the old host's one-tick-late pulse is a host artefact.",
        "Snowboard chills enemies within Radius 2.2 of Alysia on the tick after the travel spawn (FrostFactor 0.375); no knockback was ever recorded in v410.",
        "Glacial Prism bursts on expiry (payload 1985281927, 42 ticks = 1.4 s) as well as on shell break (-194620140).",
        "Arctic Wind (PolarBarrierProjectileAlt) travels its synced Range 7.5 over StopAge 0.5 s (wall centre 0.95 m median from knocked targets; Speed 3.5 puts it 5.4 m short); knockback 39 0.3 s, TargetPosition 2.4 m from the target (not KnockbackMaxRange 3.5). ConeDamage 20 + Frost 0.625 land 12-14 ticks after the knockback (2 cases: the unexplained 20-damage rows and the FrostDebuff spawns with AbilityType PolarBarrierAbilityAlt), not on contact.",
        "Unexplained: 23 Energy rises (mostly +25, no Alysia hit that tick; likely an energy share or rite outside the kit), 3 Snowstorm pulses (2 damage + 0.125 chill) on targets just outside Radius 2.09 + body by the pre-move pose, one Slow (0.5, 3 s, no AbilityType) on Astronomer.",
        "Kill tick: Avalanche/ColdSnap Frozen is not applied to a target the same hit kills (3 cases, not scored); scripts cannot see vitals (change request).",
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
