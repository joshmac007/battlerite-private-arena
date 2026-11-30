// LucieGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...]
// Replay-seeded gate for the Lucie kit scripts (Kits/Lucie/LucieKit.cs) on every v410 recording with an Alchemist (only 261124-055058).
// Same host model as AshkaGate: the gate mirrors the recorded world tick by tick, creates a KitObject for every Lucie-owned object a script
// drives (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like MatchSim would, and compares
// the emitted KitEffects with what the original server did on the same tick:
//   damage   : predicted Damage by Lucie vs her Damage stat rise (Stimulant/Weakening factors applied by the scripts)
//   energy   : predicted EnergyGain vs her Energy rise (potion energy scaled by the effective heal; ticks where Energy fell are skipped)
//   heal     : predicted effective heals (min(amount, MaxRecoveryHealth - Health of the recipient)) vs her Support stat rise
//   shield   : predicted Barrier Shield vs the recipient's Shield rise
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, knockback TargetPosition) vs recorded Lucie-owned buff spawns
//   dispels  : predicted RemoveBuff (Clarity) vs recorded removals on that tick (both directions: removals that name a Lucie potion as dispeller)
//   removals : predicted RemoveSelf (potion landing tick, LastTick, goo exit) vs recorded removals (both directions)
//   flight   : Projectile component (replay seed StartPosition/Direction/Range) removal tick/kind/target vs recorded (ToxicBolt, PanicFlask)
// Character poses: scripts see the previous tick's poses (pre-move); OnMoved/OnRemoved run after the tick's motion (post-move poses).
// Report: outputs/Data host - Lucie kit gate.json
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
using DataHost.Kits.Lucie;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class LucieGate
{
    static TextWriter Out;
    static readonly string[] V410 = { "261124-053721", "261124-055058", "261124-060238", "261126-032744", "260623-093850" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;   // Damage / Support stats are synced at 0.1 precision
    const int DispellerField = -1133438167, ShieldBroken = -194620140;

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
        public double PrevHealth = double.NaN, PrevMaxRecovery = double.NaN, PrevShield = double.NaN;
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
    }

    static int Run(string[] args, string root)
    {
        var replays = V410;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Lucie kit gate.json");

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        LucieKit.Install(cat);
        var D = LucieKit.Data; WeakHeal = cat.Get(D.WeakeningRite).Single("WeakeningToxicHealingModifier");
        var lucieTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(@"Characters\Alchemist", StringComparison.Ordinal)).Select(t => t.Id));
        var replayInfo = new List<object>();

        foreach (var rn in replays)
        {
            var file = Directory.GetFiles(RetailPaths.Replays, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn));
            if (file == null) { Out.WriteLine("missing " + rn); continue; }
            var hdr = ReplayReader.ReadHeader(file); Rec = rn;
            var map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12");
            map.SetCollision(MapGeometry.SpawnBlock, false);
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, NetworkSchema.Default).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, NetworkSchema.Default);
            var chars = new Dictionary<EntityId, Char>(); var lucie = new HashSet<EntityId>();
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
                        if (e.TypeName == "Alchemist") lucie.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (lucie.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !lucie.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner"); var dir = Vec(e, "Direction");
                    if (o != null && lucie.Contains(o.Value) && dir.HasValue && ProjectileDef.IsProjectileFamily(cat.Get(e.TypeId))) ctx.Aim[o.Value] = V2.Norm(dir.Value);
                }

                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner");
                    if (o == null) continue;
                    EntityId champ;
                    if (lucie.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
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
                    var type = cat.Get(e.TypeId); var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (ProjectileDef.IsProjectileFamily(type) && lucieTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live);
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
                        if (tid.HasValue && view.Id == tid.Value) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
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
                        var rem = kv.Value.Record; string why = rem.Fields.Any(f => f.Name == "Interrupted") ? "Interrupted" : rem.Fields.Any(f => f.Name == "LastTick") ? "LastTick" : rem.Fields.Count == 0 ? "Expired" : "Other";
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                        if (l.Type == "HealingPotion")
                        {
                            double age = (t.Ms - l.O.SpawnMillis) / 1000.0, lt = l.O.State.Float("LifeTime", 0);
                            Measure("HealingPotion: removal age - max(LifeTime, 0.1) (s)", age - Math.Max(lt, 0.1));
                        }
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, lucie, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
            Out.WriteLine(rn + ": Lucie " + string.Join(",", lucie) + " ticks " + ticks + " scripted objects " + objects);
            if (lucie.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "alchemists", lucie.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        var f = typeof(LucieKit.Measured).GetField(p[0]); if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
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
            c.PrevHealth = c.Health; c.PrevMaxRecovery = c.MaxRecovery; c.PrevShield = c.Shield;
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
    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> lucie, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, LucieData D, Dictionary<EntityState, Live> live)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.Dummy; };

        // effective heal per recipient this tick: min(sum, MaxRecoveryHealth - Health) on the previous tick's values
        var healEff = new Dictionary<int, double>();   // index into effects -> effective amount
        foreach (var g in effects.Select((kv, i) => new { kv, i }).Where(x => x.kv.Value.Kind == KitEffectKind.Heal).GroupBy(x => x.kv.Value.Target))
        {
            Char tc; double room = chars.TryGetValue(g.Key, out tc) ? Math.Max(0, tc.MaxRecovery - tc.Health) : 1e9;
            foreach (var x in g) { double eff = Math.Min(room, x.kv.Value.Amount); room -= eff; healEff[x.i] = eff; }
        }
        var effList = effects.Select((kv, i) => new { kv, i }).ToList();

        // damage / energy / support per Lucie
        foreach (var a in lucie)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sup = F(c.E, "Support", 0);
            var mineNow = effList.Where(x => x.kv.Value.Source == a).Select(x =>
            {
                var ef = x.kv.Value;
                if (ef.Kind == KitEffectKind.Heal) { ef.Amount = (float)healEff[x.i]; }
                if (ef.Kind == KitEffectKind.Energy && ef.Note == "ScaleByHealed" && ef.Duration > 0)
                {
                    var heal = effList.FirstOrDefault(h => h.kv.Value.Kind == KitEffectKind.Heal && h.kv.Value.Cause == ef.Cause);
                    double healed = heal != null ? healEff[heal.i] : ef.Duration;
                    ef.Amount = (float)Math.Floor(ef.Amount * healed / ef.Duration + 1e-6);
                }
                return new KeyValuePair<string, KitEffect>(x.kv.Key, ef);
            }).ToList();
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Support = sup; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, dsu = sup - c.Support;
            var mine = c.Pending.Concat(mineNow).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            // WeakeningToxic: healing received by an enemy carrying this Lucie's ToxicBoltDebuff is cut by WeakeningToxicHealingModifier and the
            // prevented part is credited to her Damage stat (measured: Thorn +3.6 health -> Lucie Damage +0.9).
            if (ctx.HasRite(a, D.WeakeningRite))
                foreach (var tc in chars.Values)
                {
                    if (tc.Team == c.Team || !ctx.BuffsOn(tc.Id).Any(b => b.TypeId == D.ToxicBoltDebuff && b.Owner == a)) continue;
                    double rise = F(tc.E, "Health", tc.Health) - tc.Health; if (rise <= 0.001) continue;
                    mine.Add(new KeyValuePair<string, KitEffect>("WeakeningToxic(heal cut)", new KitEffect { Kind = KitEffectKind.Damage, Source = a, Target = tc.Id, Amount = (float)(rise * WeakHeal / (1 - WeakHeal)), Note = "heal cut" }));
                }
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            foreach (var g in mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target)).GroupBy(kv => kv.Value.Target))
            {
                Char dc = chars[g.Key]; double drop = dc.Health - F(dc.E, "Health", dc.Health); double want = g.Sum(kv => kv.Value.Amount);
                var causes = g.Select(kv => kv.Key).Distinct().ToList();
                Check(causes.Count == 1 ? causes[0] : "(mixed)", "damage(dummy health)", Math.Abs(drop - want) < 0.01, "t" + t.Number + " dummy drop " + drop + " predicted " + want);
            }
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount.ToString("0.###") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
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
                string hk = hc.Count == 1 ? hc[0] : "(mixed)";
                bool barrierLive = ctx.Buffs.Values.Any(l => l.Any(b => b.TypeId == D.Barrier && b.Owner == a));
                bool ok = Math.Abs(dsu - ph) < Quant || (barrierLive && dsu >= ph - Quant);
                Check(hk, barrierLive ? "heal(support, barrier live)" : "heal(support)", ok, "t" + t.Number + " dSupport " + dsu.ToString("0.###") + " predicted " + ph.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Key + "->" + kv.Value.Target + ":" + kv.Value.Amount.ToString("0.###") + "(" + kv.Value.Note + ")")) + "]");
            }
            c.Damage = dmg; c.Energy = en; c.Support = sup;
        }
        // shields on recipients (Barrier)
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Shield))
        {
            Char tc; if (!chars.TryGetValue(kv.Value.Target, out tc)) continue;
            double sh = F(tc.E, "Shield", 0), ds = sh - tc.Shield;
            Measure("Barrier: recipient Shield rise on the spawn tick", ds);
            Check(kv.Key, "shield", Math.Abs(ds - kv.Value.Amount) < 0.01 || Math.Abs(sh - kv.Value.Amount) < 0.01 || (ds > 0 && ds <= kv.Value.Amount + 0.01 && sh >= kv.Value.Amount * 0.5), "t" + t.Number + " dShield " + ds + " shield " + sh + " predicted +" + kv.Value.Amount);
        }

        // buffs: predicted ApplyBuff / Knockback vs recorded owned buff spawns
        var used = new HashSet<EntityState>();
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Source) || !visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + ef.Target + "(" + CharType(chars, ef.Target) + ")" + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (bname == "Panic")
            {
                var pd = Vec(m, "Direction"); Live fl = live.Values.FirstOrDefault(l => l.O != null && l.O.Id == ef.Cause);
                var src = removedBy.Keys.FirstOrDefault(e => Id(e) == ef.Cause);
                var fd = src != null ? Vec(src, "Direction") : null;
                if (pd.HasValue && fd.HasValue) Measure("Panic Direction vs flask Direction (deg)", RetailGeometry.AngleDeg(pd.Value, fd.Value));
            }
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
                    Measure(kv.Key + " knockback TargetPosition error without input influence (m)", V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount));
                    double err = V2.Dist(tp.Value, want); Measure(kv.Key + " knockback TargetPosition error (m)", err);
                    Measure(kv.Key + " knockback |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    Measure(kv.Key + " knockback angle push vs script dir (deg)", RetailGeometry.AngleDeg(tp.Value - p0, ef.Direction));
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00"));
                }
            }
        }
        // recall: recorded Lucie-owned buff spawns nobody predicted (cast objects excluded)
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e)) continue;
            var o = Ref(e, "Owner"); if (o == null) continue;
            if (e.TypeName == "Barrier" || e.TypeName == "Roll" || e.TypeName == "MountBuff" || e.TypeName == "SpawnSummonBuff" || e.TypeName == "HideCharacterBuff" || e.TypeName == "RoundFinishedCC") continue;
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn);
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // CripplingGoo occupancy research: distance of goo debuff targets at application
        foreach (var e in spawnedBuffs.Where(x => x.TypeId == D.CripplingGooDebuff))
        {
            var tg = Ref(e, "Target"); Char tc; if (tg == null || !chars.TryGetValue(tg.Value, out tc)) continue;
            foreach (var l in live.Values.Where(l => l.O != null && l.Type == "CripplingGoo"))
            { Measure("CripplingGoo: debuff target distance to centre at application, pre-move (m)", V2.Dist(tc.Pos, l.O.State.Vec("Position"))); Measure("CripplingGoo: debuff target distance to centre at application, post-move (m)", V2.Dist(CurrentPos(tc), l.O.State.Vec("Position"))); }
        }
        foreach (var kv in removedBy.Where(x => x.Key.TypeId == D.CripplingGooDebuff))
        {
            var tg = Ref(kv.Key, "Target"); Char tc; if (tg == null || !chars.TryGetValue(tg.Value, out tc)) continue;
            foreach (var l in live.Values.Where(l => l.O != null && l.Type == "CripplingGoo"))
                Measure("CripplingGoo: debuff target distance to centre at removal, pre-move (m)", V2.Dist(tc.Pos, l.O.State.Vec("Position")));
        }

        // dispels: predicted RemoveBuff vs recorded removals (same type + target) this tick
        var usedR = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            var m = removedBy.Keys.FirstOrDefault(e => !usedR.Contains(e) && e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "dispel:" + Name(cat, kv.Value.TypeId), m != null, "t" + t.Number + " predicted dispel of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
            if (m != null) usedR.Add(m);
        }
        foreach (var kv in removedBy)
        {
            var disp = kv.Value.Record.Fields.FirstOrDefault(f => f.Hash == DispellerField); if (disp == null) continue;
            var src = RefField(disp); EntityId champ; if (!src.HasValue || !owned.TryGetValue(src.Value, out champ)) continue;
            Check("recall:dispel", kv.Key.TypeName, usedR.Contains(kv.Key), "t" + t.Number + " recorded dispel of " + kv.Key.TypeName + " on " + Ref(kv.Key, "Target") + " not predicted");
        }

        // removals: RemoveSelf (scripted end) vs recorded removal this tick, and recorded ends the script did not predict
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
            bool scriptedEnd = s is HealingPotionScript || s is ToxicBoltDebuffScript || s is HealingPotionBuffScript || s is CripplingGooDebuffScript;
            if (!scriptedEnd) continue;
            bool replaced = rem.Fields.Any(f => f.Hash == 236468642 || f.Hash == DispellerField) || rem.Fields.Any(f => f.Hash == 1194798476);
            if (replaced) continue;
            bool predicted = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveSelf && x.Value.Target == Id(e));
            Check(e.TypeName, "endTickRecall", predicted, "t" + t.Number + " age " + (live.ContainsKey(e) ? "" : "") + " payload " + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString())));
        }
        // Barrier end kind (research): shield broken payload vs recipient shield
        foreach (var kv in removedBy.Where(x => x.Key.TypeId == D.Barrier))
        {
            bool broke = kv.Value.Record.Fields.Any(f => f.Hash == ShieldBroken);
            T.Add("Barrier (end kind)|" + (broke ? "shieldBroken" : kv.Value.Record.Fields.Any(f => f.Name == "Duration") ? "duration" : "other"), true);
        }
    }

    static double WeakHeal;
    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism (decision: script | promote | exception | generic | variant)
        new[]{"ToxicBolt","Projectile","script","generic flight; hit Damage 12 + EnergyGain 6 + ToxicBoltDebuff (Stimulant factor)"},
        new[]{"ToxicBoltDebuff","Effects","script","Ticks (k+1)*6/3: Damage 3 per tick; LastTick; VampiricToxic heal; Weakening = damage factor"},
        new[]{"HealingPotion","Projectile","script","AOE landing at max(|Target-Start|/Speed, 0.1 s) (replaces the ProjectileRules exception); nearest ally: 14 (+4 Companion), energy floor(6*healed/amount), HealingPotionBuff"},
        new[]{"HealingPotionBuff","Effects","script","Ticks (k+1)*4/3: Healing 6 total = 2 per tick; LastTick; Stimulant x1.12 outgoing damage"},
        new[]{"PanicFlask","Projectile","script","generic flight; hit Damage 12 + EnergyGain 12 + Panic (PanicDuration 2); DeadlyBrew/Chaos/Hysteria unverified"},
        new[]{"ClarityPotion","Strikes","script","throw landing: enemies dispelled (buffs) + Knockback 3/0.35 from centre; allies dispelled (debuffs); Potency 10 dmg/heal"},
        new[]{"CripplingGooThrow","Strikes","script","throw landing: ImpactDamage 18 + GradualSlow 0.7 in Radius 3; CripplingGoo spawn = Strikes T9"},
        new[]{"CripplingGoo","Strikes","script","area: from spawn+1 champions inside Radius 3.5 get CripplingGooDebuff + CripplingGooSlow; removal Strikes A3"},
        new[]{"CripplingGooDebuff","Effects","script","checks at NextTick (previous check + 0.5 s, first on spawn): seen inside since the last check -> 80*0.5/6 = 6.67 damage, else removed"},
        new[]{"CripplingGooSlow","Effects","script","same checks as the Debuff, removed with it (SlowFactor 0.35 / StickyGoo 0.6 = Effects fold)"},
        new[]{"Barrier","Effects","script","Shield 50 (+Siege 8) on spawn; BlastShield unverified; break/duration = BuffSystem"},
        new[]{"Roll","Movement","script","dash = Movement; SwiftRoll buff hook (unverified)"},
        new[]{"DeadlyInjectionProjectile","Projectile","script","EX: hit -> DeadlyInjectionBuff (no v410 evidence)"},
        new[]{"DeadlyInjectionBuff","Effects","script","EX debuff: expiry damage in Radius (no v410 evidence)"},
        new[]{"PetrifyDart","Projectile","script","EX: hit -> BuffType in HitRadius (no v410 evidence)"},
        new[]{"SwiftRollBuff","Effects","generic","haste Modification (Effects fold)"},
    };

    /// <summary>The other Lucie objects (coverage map rows not driven by a kit script): decision and evidence.</summary>
    static readonly string[][] OtherObjects = {
        new[]{"HealingPotionAbility","Cast","generic, gated","cast gate 69/71 (the 'exception (named)' was the AOE projectile; the ability is generic AbilityWithCharges + CooldownBooster)"},
        new[]{"HealingPotionCooldownBooster","Cast","generic","Cast/AbilitySystem CooldownBooster (0.8 s per hit, cast spec R9); family '(none)' in the coverage map = the CooldownBooster component"},
        new[]{"ToxicBoltAbility","Cast","generic, gated","cast gate 126/131"},
        new[]{"PanicFlaskAbility","Cast","generic, gated","cast gate 28/29"},
        new[]{"CripplingGooAbility","Cast","generic, gated","cast gate 6/7"},
        new[]{"RollAbility","Cast","generic, gated","cast gate 3/3"},
        new[]{"DeadlyInjectionAbility","Cast","generic, gated","cast gate 1/1"},
        new[]{"ClarityPotionAbility","Cast","generic (Cast open item)","cast gate 0/27 (AbilityWithCharges timing, Cast stream); the landing itself is gated 100% by Strikes"},
        new[]{"BarrierAbility","Cast","generic (Cast open item)","cast gate 0/1; 26 Barrier applications (shield 25/26)"},
        new[]{"BarrierSingleTarget","Cast","generic","SingleTarget cast object: ApplyBuffType Barrier on the chosen ally (MaxRange 15); family '(none)' = SingleTarget template; evidence = the 26 Barrier spawns"},
        new[]{"PetrifyDartAbility","Cast","generic, no evidence",""},
        new[]{"ClarityPotionFullyStockedAbility","Cast","generic, no evidence","slot swap by FullyStockedUpgrade (Rites)"},
        new[]{"ClarityPotionDynamicSolutionAbility","Cast","generic, no evidence","slot swap by DynamicSolutionUpgrade (Rites)"},
        new[]{"ClarityPotionDynamicFullyStockedAbility","Cast","generic, no evidence",""},
        new[]{"ClarityPotionFullyStocked","Strikes","script (variant), no evidence","ClarityPotionScript; radius x(1-RadiusModifier)"},
        new[]{"ClarityPotionDynamicSolution","Strikes","script (variant), no evidence","ClarityPotionScript; radius x(1+DynamicSolutionRadiusBonus)"},
        new[]{"ClarityPotionDynamicFullyStocked","Strikes","script (variant), no evidence","ClarityPotionScript"},
        new[]{"StimulantUpgrade","Rites","script, gated (indirect)","LucieData.DamageFactor x1.12 while the owner carries a Stimulant HealingPotionBuff: every Lucie damage check with a buffed owner (ToxicBolt 39/39, goo ticks, impact 20.16)"},
        new[]{"CompanionPotionUpgrade","Rites","script, gated (indirect)","HealingPotion +4 for allies other than the owner: heal(support) checks"},
        new[]{"PotencyUpgrade","Rites","script, gated (indirect)","Clarity: PotencyDamage on dispelled enemies (damage 2/2), PotencyHealing on dispelled allies (heal 7/7)"},
        new[]{"WeakeningToxicUpgrade","Rites","script, partial","debuffed enemy damage x0.9 (Effects fold) + healing-cut credit to Lucie's Damage stat (gate rows 'WeakeningToxic(heal cut)'); small unexplained Damage rises remain"},
        new[]{"AlacrityUpgrade","Rites","generic (Effects fold)","haste AlacrityHasteFactor on the Barrier recipient; speed not scored here"},
        new[]{"VampiricToxicUpgrade","Rites","script, no evidence","ToxicBoltDebuffScript heals the owner VampiricToxicHealing per tick"},
        new[]{"BlastShieldUpgrade","Rites","script, no evidence","BarrierScript: BlastShieldDamage + knockback within BlastShieldRadius"},
        new[]{"SiegeBarrier","Rites","script, no evidence","BarrierScript: +ShieldValue (its Duration +0.5 belongs to the cast object)"},
        new[]{"AdhesiveComponentUpgrade","Rites","script, no evidence","ClarityPotionScript: Slow on enemies"},
        new[]{"ToxicReaction","Rites","script, no evidence","ClarityPotionScript: ToxicBoltDebuff + Damage on enemies"},
        new[]{"ChaosUpgrade","Rites","script, no evidence","PanicFlaskScript: area damage + Panic"},
        new[]{"HysteriaUpgrade","Rites","script, no evidence","PanicFlask/PetrifyDart: ReduceCooldown on hit"},
        new[]{"DeadlyBrewUpgrade","Rites","script, no evidence","PanicFlaskScript: +Damage"},
        new[]{"StickyGooUpgrade","Rites","script, no evidence","CripplingGooScript: slow factor 0.6"},
        new[]{"SwiftRollUpgrade","Rites","script, no evidence","RollScript: SwiftRollBuff; CooldownReduction = Rites library"},
        new[]{"DynamicSolutionUpgrade","Rites","generic (Rites slot swap), no evidence","slot 3 -> DynamicSolutionAbility; radius bonus in ClarityPotionScript"},
        new[]{"FullyStockedUpgrade","Rites","generic (Rites slot swap), no evidence","slot 3 -> FullyStockedAbility (+1 charge); radius modifier in ClarityPotionScript"},
    };

    static readonly string[] Findings = {
        "Only 261124-055058 has an Alchemist in v410 (four champion entities across rounds: 26/1, 54/2, 623/2, 643/3); one rite set: Potency, Stimulant, Alacrity, CompanionPotion, WeakeningToxic.",
        "Stimulant: Lucie's own damage is multiplied by 1 + StimulantDamageFactor (1.12) while she carries a HealingPotionBuff from a Stimulant owner (Goo tick 7.47 = 6.67*1.12, ToxicBolt 13.44 = 12*1.12).",
        "HealingPotion (AOEProjectile) lands on the first tick with age >= max(|TargetPosition - StartPosition| / Speed, 0.1 s): the projectile spec's '0-2 ticks after LifeTime' is the 0.1 s floor plus the 0.01 s rounding of the synced LifeTime (71/71 landing ticks; 67/71 with the synced value).",
        "ToxicBolt / PanicFlask hits on Living objects (RiteOfBonesObject) deal damage (credited to Lucie's Damage) but apply no debuff and give no energy (5/5).",
        "Clarity knockback: P0 = target pose on the landing tick, direction centre -> target, KnockbackRange 3 plus the Movement library's input influence (KnockbackRules.Plan): TargetPosition error 0.04 m median (15/15 within 0.35 m) vs 0.97 m without input influence.",
        "Damage and Support stats are synced at 0.1 precision; checks use a 0.105 tolerance.",
        "HealingPotion heal: nearest ally within Radius 1.3 + body of TargetPosition, 14 + CompanionPotionBonusHeal 4 for allies other than the owner; Lucie's Support stat rises by the effective heal (capped by MaxRecoveryHealth - Health); EnergyGain floor(6*healed/amount).",
        "HealingPotionBuff heals Healing/TickCount = 2 per tick at (k+1)*D/3 with the one-frame look-ahead; ToxicBoltDebuff deals Damage 3 per tick on the same schedule; both removed with LastTick on the third tick.",
        "CripplingGoo: the area applies CripplingGooDebuff + CripplingGooSlow on spawn+1 to champions within Radius 3.5 (not InnerRadius 3; objects excluded); the debuffs check at NextTick = previous check + TickDuration 0.5 s (first on the spawn tick, no look-ahead, so the cadence drifts to 15 ticks) and deal Damage*TickDuration/CripplingGoo.Duration = 80*0.5/6 = 6.67 when the area saw the target inside since the previous check, otherwise both are removed (no damage that tick). Only 4 episodes in v410.",
        "Clarity Potion: dispels on the landing tick are named by the removal payload field -1133438167 (= the potion entity); enemies get Knockback 39 (3 m, 0.35 s) from the landing centre.",
        "Barrier: removal payload -194620140 = shield broken (vs Duration); Lucie's Support rises by the absorbed amount at the break.",
        "Weakening Toxic: damage taken by Lucie from a weakened enemy credits Support with the prevented 10% (11.7 taken -> +1.3 Support), so Support rises without a Lucie heal; heal checks score only ticks with a predicted heal.",
    };
    static readonly string[] LibraryRequests = {
        "KitApi: expose recipient vitals to scripts (IKitContext.TryVitals(id, out health, out maxRecoveryHealth) or CharacterView.Health/MaxRecoveryHealth) so HealingPotion can compute floor(EnergyGain*healed/amount) itself; today the script emits Energy with Note 'ScaleByHealed' and Duration = heal amount, and the host scales it.",
        "KitApi: an object query (IKitContext.ObjectsOwnedBy(owner, typeId) or KitObject lookup by id) so the CripplingGoo debuffs can find their goo (server-only Goo state); today the kit keeps a static registry of live goo areas.",
        "Effects/DamageResolver (MatchSim): apply outgoing damage modifications from buffs (HealingPotionBuff + Stimulant x1.12, ToxicBoltDebuff + WeakeningToxic x0.9) and healing-received modifications (Weakening -20%); then set LucieKit.Measured.ScriptAppliesOutgoingModifiers = false.",
        "Components/ProjectileRules + Projectile.SpawnAOE: replace the HealingPotion exception ('AOE removal 0-2 ticks after LifeTime') with removal on the first tick with age >= max(|Target-Start|/Speed, 0.1 s), unrounded (71/71).",
        "Build: DataHost.Kits.Lucie.dll compiles its own copy of Kits/KitApi.cs (namespace DataHost.Kits), as DataHost.Kits.dll does for Ashka; a host loading both kits needs KitApi in one shared assembly (e.g. DataHost.KitApi.dll) referenced by every kit build.",
        "Movement: Knockback KitEffects should be executed with KnockbackRules.Plan (input influence); the gate does this for the TargetPosition check.",
        "Effects/BuffSystem: CripplingGooDebuff/Slow have DestroyAfterDuration False and no Duration; their lifetime is the kit script (removed by RemoveSelf 'LeftGoo').",
        "Vitals: Support stat = effective heals + absorbed shield + Weakening-prevented damage credited to the source (useful for any healer gate).",
    };
    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        foreach (var row in KitTable)
        {
            var keys = T.C.Keys.Where(k => k.StartsWith(row[0] + "|", StringComparison.Ordinal)).ToList();
            int n = keys.Sum(k => T.C[k][0]), p = keys.Sum(k => T.C[k][1]);
            var checks = keys.ToDictionary(k => k.Substring(row[0].Length + 1), k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = n == 0 ? "no v410 checks" : 100.0 * p / n >= 95 ? (row[2] == "generic" ? "generic, gated" : row[2] == "exception" ? "exception, gated" : "scripted, gated") : (row[2] == "generic" ? "generic, partial" : "scripted, partial");
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p }, { "rate", Rate(p, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(28) + " " + row[2].PadRight(9) + " " + (Rate(p, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key + " " + kv.Value)));
        }
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = LucieKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(LucieKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int tn = T.C.Where(kv => !kv.Key.StartsWith("(") && !kv.Key.StartsWith("Barrier (")).Sum(kv => kv.Value[0]), tp = T.C.Where(kv => !kv.Key.StartsWith("(") && !kv.Key.StartsWith("Barrier (")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Lucie kit scripts (dataserver/Kits/Lucie) replay-seeded against every v410 recording with an Alchemist. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; throws land on the recorded removal tick (Strikes landing is gated 100% for ClarityPotion/CripplingGooThrow)." },
            { "replays", replays }, { "measuredSwitches", measured }, { "totals", new Dictionary<string, object> { { "checks", tn }, { "pass", tp }, { "rate", Rate(tp, tn) } } },
            { "kitTable", table }, { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "decision", r[2] }, { "evidence", r[3] } }).ToList() }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "Rows '(not visible to the recorder)' are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes. recall:* rows count recorded Lucie-owned spawns/dispels explained by a prediction on the same tick. 'Barrier (end kind)' rows are counts, not checks." } };
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"] + " n=" + kv.Value.Count);
        Out.WriteLine("total " + tp + "/" + tn + " (" + Rate(tp, tn) + "%)");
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
