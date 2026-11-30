// SiriusGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...]
// Replay-seeded gate for the Sirius kit scripts (Kits/Sirius/SiriusKit.cs) on every v410 recording with an Astronomer (261124-053721 and
// 261124-060238: 796 attributed releases). Same host model as the Ashka/Lucie/Thorn gates: the gate mirrors the recorded world tick by tick,
// creates a KitObject for every Sirius-owned object a script drives (state seeded from the synced spawn fields and later updates), calls
// OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like MatchSim would, and compares the emitted KitEffects with what the original server did
// on the same tick:
//   damage   : predicted Damage by Sirius vs his Damage stat rise (0.1 precision)
//   energy   : predicted EnergyGain vs his Energy rise; Astral Beam costs (negative Energy effects) vs his Energy drop on beam ticks
//   heal     : predicted effective heals (min(amount, MaxRecoveryHealth - Health)) vs his Support stat rise
//   shield   : predicted Shield (LunarStrike petrify shield) vs the recipient's Shield rise
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, knockback TargetPosition) vs recorded Sirius-owned buff spawns
//   unbuff   : predicted RemoveBuff (AstralBuff beam exit) vs recorded removals; recorded AstralBuff removals the script did not predict
//   rage     : predicted Solar Energy progress (ReduceCooldown "ChargeProgress") vs the RageTickTimer jump / Rage 0->1 on that tick; every
//              recorded Rage 0->1 explained by the timer (RageTickTime) or a predicted progress (recall)
//   melee    : Strikes Melee component hit list (owner post-move pose + synced aim) vs recorded TargetsHit; scripts get OnHit for the
//              recorded TargetsHit (replay seed)
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded (CrescentGale)
// Character poses: scripts see the previous tick's poses (pre-move); OnMoved/OnRemoved run after the tick's motion (post-move poses).
// Report: outputs/Data host - Sirius kit gate.json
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
using DataHost.Kits.Sirius;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class SiriusGate
{
    static TextWriter Out;
    static readonly string[] V410 = { "261124-053721", "261124-055058", "261124-060238", "261126-032744", "260623-093850" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;   // Damage / Support stats are synced at 0.1 precision
    const int ShieldBroken = -194620140, ReplacedField = 236468642;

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
    static List<EntityId> IdList(EntityState e, string f)
    {
        var l = new List<EntityId>(); var items = e.GetItems(f); if (items == null) return l;
        foreach (var it in items) { if (it == null) continue; var m = IdRx.Match(it.ToString()); if (m.Success && m.Groups[1].Value != "0") l.Add(new EntityId(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))); }
        return l;
    }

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
        public double PrevHealthForSelf = double.NaN; public double Health, MaxRecovery, Shield, Energy, Damage, Support, Rage = double.NaN, RageTimer = double.NaN; public bool HaveStats;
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
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Projectile P; public EntityId Owner; public HashSet<EntityId> MeleeHits;
    }

    static int Run(string[] args, string root)
    {
        var replays = V410;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Sirius kit gate.json");

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        SiriusKit.Install(cat);
        var D = SiriusKit.Data;
        var siriusTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(@"Characters\Astronomer", StringComparison.Ordinal)).Select(t => t.Id));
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
            var chars = new Dictionary<EntityId, Char>(); var sirius = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            int ticks = 0, objects = 0, releases = 0;
            foreach (var t in w.Ticks())
            {
                ticks++;
                ctx.Now = t.Ms; int fr; ctx.Frame = frame.TryGetValue(t.Number, out fr) ? fr : 34;
                foreach (var e in t.Spawned)
                    if (e.Has("Health") && e.Has("MaxHealth"))
                    {
                        RetailState rs; var ct = cat.Get(e.TypeId);
                        var c = new Char { E = e, Id = Id(e), Dummy = e.TypeName == "ArenaDummy", Radius = ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f }; chars[c.Id] = c;
                        if (e.TypeName == "Astronomer") sirius.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (sirius.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !sirius.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }

                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    if (o == null) continue;
                    EntityId champ;
                    if (sirius.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                    if (TypeRef(e, "AbilityType") != 0 && siriusTypes.Contains(e.TypeId)) releases++;
                }
                foreach (var e in t.Spawned) if (e.TypeName == "SpawnSummonBuff") { var tg = Ref(e, "Target"); if (tg.HasValue) RoundMark[tg.Value] = t.Number; }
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
                    if (ProjectileDef.IsProjectileFamily(type) && siriusTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live);
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                    if (MeleeDef.IsMelee(type)) { l.MeleeHits = new HashSet<EntityId>(); ScoreMelee(l, e, type, champ, chars, ctx, t); }
                }
                // 3. contacts: melee hit lists (recorded TargetsHit), projectile flights and recorded projectile hits
                foreach (var l in live.Values.ToList())
                {
                    if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                    if (l.MeleeHits != null && l.O != null)
                        foreach (var h in IdList(l.E, "TargetsHit"))
                        {
                            if (l.MeleeHits.Contains(h)) continue;
                            var view = ctx.Views.FirstOrDefault(v => v.Id == h); if (view.Id != h) continue;
                            l.MeleeHits.Add(h);
                            if (t.Ms > l.O.SpawnMillis) Measure(l.Type + " TargetsHit added after the spawn tick (ticks)", (t.Ms - l.O.SpawnMillis) / 34.0);
                            ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
                        }
                }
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
                        var rem = kv.Value.Record;
                        string why = rem.Fields.Any(f => f.Name == "Interrupted") ? "Interrupted" : rem.Fields.Any(f => f.Name == "LastTick") ? "LastTick" : rem.Fields.Any(f => f.Hash == ShieldBroken) ? "ShieldBroken"
                            : rem.Fields.Any(f => f.Hash == ReplacedField) ? "Replaced" : rem.Fields.Count == 0 ? "Expired" : "Other";
                        // Trance trigger (host): the counter's TriggerBuff spawns for the same owner on the removal tick
                        if (l.Type == "SunriseTrance" && spawnedOwned.Any(x => x.TypeName == "SunriseFly" && owned[Id(x)] == l.Owner)) why = "Triggered";
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                        if (l.Type == "SunriseTrance") T.Add("SunriseTrance (end kind)|" + why, true);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, sirius, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
            Out.WriteLine(rn + ": Sirius " + string.Join(",", sirius) + " ticks " + ticks + " scripted objects " + objects + " releases " + releases);
            if (sirius.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "astronomers", sirius.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects }, { "releases", releases },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        var f = typeof(SiriusKit.Measured).GetField(p[0]); if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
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

    // ------------------------------------------------------------ melee (Strikes Melee component vs recorded TargetsHit)
    static void ScoreMelee(Live l, EntityState e, RetailType type, EntityId champ, Dictionary<EntityId, Char> chars, Ctx ctx, ReplayTick t)
    {
        Char oc; if (!chars.TryGetValue(champ, out oc)) return;
        var def = MeleeDef.For(type);
        var aim = Vec(oc.E, def.AimField) ?? Vec(oc.E, "AimDirection");
        if (!aim.HasValue) return;
        var m = Melee.Spawn(def, Id(e), champ, l.O.Team, CurrentPos(oc), V2.Norm(aim.Value), ctx);
        var rec = new HashSet<EntityId>(IdList(e, "TargetsHit").Where(chars.ContainsKey));
        var pred = new HashSet<EntityId>(m.TargetsHit.Where(chars.ContainsKey));
        Check(type.Name, "melee:targetsHit", rec.SetEquals(pred), "t" + t.Number + " recorded [" + string.Join(",", rec) + "] predicted [" + string.Join(",", pred) + "]");
    }

    // ------------------------------------------------------------ comparison
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) {
        "AstralBeamBuff", "PrismaticStrike", "PrismaticStrikeChannel", "SunriseTrance", "SunriseFly", "SunriseDaybreakFly", "CelestialSplit", "ExtendedCelestialSplit", "CelestialRift",
        "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "EffectEventSpell" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> sirius, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, SiriusData D, Dictionary<EntityState, Live> live)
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

        foreach (var a in sirius)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sup = F(c.E, "Support", 0);
            double rage = F(c.E, "Rage", c.Rage), timer = F(c.E, "RageTickTimer", c.RageTimer);
            var mineNow = effList.Where(x => x.kv.Value.Source == a).Select(x =>
            {
                var ef = x.kv.Value;
                if (ef.Kind == KitEffectKind.Heal) ef.Amount = (float)healEff[x.i];
                if (ef.Kind == KitEffectKind.Energy && ef.Note == "ScaleByHealed" && ef.Duration > 0)
                {
                    var heal = effList.FirstOrDefault(h => h.kv.Value.Kind == KitEffectKind.Heal && h.kv.Value.Cause == ef.Cause);
                    double healed = heal != null ? healEff[heal.i] : ef.Duration;
                    double raw = ef.Amount * healed / ef.Duration; float mode = SiriusKit.Measured.SunlightEnergyRounding;
                    ef.Amount = (float)(mode == 0 ? Math.Floor(raw + 1e-6) : mode == 1 ? Math.Round(raw) : Math.Ceiling(raw - 1e-6));
                }
                return new KeyValuePair<string, KitEffect>(x.kv.Key, ef);
            }).ToList();
            // ---- Solar Energy (Rage) progress: scored every tick (Rage/RageTickTimer are on the champion row)
            var prog = mineNow.Where(kv => kv.Value.Kind == KitEffectKind.ReduceCooldown && kv.Value.TypeId == D.ChargedAbility).ToList();
            if (!double.IsNaN(c.Rage) && !double.IsNaN(rage))
            {
                double jump = timer - c.RageTimer - ctx.Frame / 1000.0;
                bool gained = c.Rage < 0.5 && rage > 0.5;
                foreach (var kv in prog)
                {
                    string k = kv.Value.Note.Substring("ChargeProgress:".Length);
                    if (c.Rage > 0.5) { T.Add("(Solar Energy already charged)|" + k, true); continue; }
                    bool ok = gained || Math.Abs(jump - kv.Value.Amount) < 0.08;
                    Check(kv.Key, "rage:" + k, ok, "t" + t.Number + " Rage " + c.Rage + "->" + rage + " timer " + c.RageTimer.ToString("0.###") + "->" + timer.ToString("0.###") + " predicted +" + kv.Value.Amount);
                }
                bool roundStart = removedBy.Keys.Any(x => x.TypeName == "PreRoundPhase" || x.TypeName == "ElevatorPhase");
                if (gained && roundStart && prog.Count == 0) { T.Add("SolarEnergy (gain source)|round start (host SetChargedReady)", true); gained = false; }
                if (gained)
                {
                    bool timerDue = !double.IsNaN(c.RageTimer) && c.RageTimer + ctx.Frame / 1000.0 >= D.RageTickTime - 0.01;
                    bool explained = timerDue || prog.Count > 0;
                    string k = prog.Count > 0 ? "kit progress" : timerDue ? "RageTickTimer" : "unexplained";
                    Check("SolarEnergy", "rageGainRecall", explained, "t" + t.Number + " Rage 0->1 timer " + c.RageTimer.ToString("0.###") + " no predicted source; spawned owned [" + string.Join(",", spawnedOwned.Select(x => x.TypeName)) + "] removed [" + string.Join(",", removedBy.Keys.Select(x => x.TypeName).Distinct()) + "]");
                    T.Add("SolarEnergy (gain source)|" + k, true);
                }
                else if (c.Rage < 0.5 && rage < 0.5 && !double.IsNaN(c.RageTimer) && jump > 0.5)
                    Check("SolarEnergy", "timerJumpRecall", prog.Count > 0, "t" + t.Number + " timer jump " + jump.ToString("0.###") + " (" + c.RageTimer.ToString("0.###") + "->" + timer.ToString("0.###") + ")");
                if (gained && prog.Count == 0 && !(c.RageTimer + ctx.Frame / 1000.0 >= D.RageTickTime - 0.01))
                {
                    int lastSpawn; Measure("SolarEnergy: unexplained Rage gain - Sirius's last SpawnSummonBuff (ticks)", RoundMark.TryGetValue(a, out lastSpawn) ? t.Number - lastSpawn : -1);
                }
            }
            c.Rage = rage; c.RageTimer = timer;

            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Support = sup; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, dsu = sup - c.Support;
            var mine = c.Pending.Concat(mineNow).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount.ToString("0.###") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            foreach (var g in mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && isDummy(kv.Value.Target)).GroupBy(kv => kv.Value.Target))
            {
                Char dc = chars[g.Key]; double drop = dc.Health - F(dc.E, "Health", dc.Health); double want = g.Sum(kv => kv.Value.Amount);
                var causes = g.Select(kv => kv.Key).Distinct().ToList();
                Check(causes.Count == 1 ? causes[0] : "(mixed)", "damage(dummy health)", Math.Abs(drop - want) < 0.01, "t" + t.Number + " dummy drop " + drop + " predicted " + want);
            }
            var gains = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a && kv.Value.Amount > 0).ToList();
            var costs = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a && kv.Value.Amount < 0).ToList();
            double pe = gains.Sum(kv => kv.Value.Amount), pc = costs.Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            if (costs.Count > 0)
            {
                Measure("AstralBeam: recorded Energy delta - predicted (cost + gain)", de - (pe + pc));
                Check("AstralBeamBuff", "energyCost", Math.Abs(de - (pe + pc)) < 1.01, "t" + t.Number + " dEnergy " + de.ToString("0.###") + " predicted " + (pe + pc).ToString("0.###"));
                c.Energy = Math.Max(0, c.Energy + pc);   // gains below are judged after the cost
                de = en - c.Energy;
            }
            if (de >= -0.001 && (pe > 0 || de > 0.001) && costs.Count == 0)
            {
                var ec = gains.Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                if (ec.Count == 0) Check(ek, "energy", false, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " removed [" + string.Join(",", removedBy.Keys.Select(x => x.TypeName).Distinct()) + "] spawned owned [" + string.Join(",", spawnedOwned.Select(x => x.TypeName)) + "]");
                else Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe + " [" + string.Join(", ", gains.Select(kv => kv.Key + ":" + kv.Value.Amount + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            }
            if (SelfHealOnHealth)
            {
                var selfH = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal && kv.Value.Target == a && kv.Key.StartsWith("AstralSelf")).ToList();
                if (selfH.Count > 0)
                {
                    double dh = F(c.E, "Health", c.Health) - c.PrevHealthForSelf, want = selfH.Sum(kv => kv.Value.Amount);
                    if (dh >= -0.001) Check("AstralSelfBuff", "selfHeal(health)", Math.Abs(dh - want) < Quant, "t" + t.Number + " dHealth " + dh.ToString("0.###") + " predicted " + want.ToString("0.###"));
                    mine = mine.Where(kv => !selfH.Contains(kv)).ToList();
                }
            }
            c.PrevHealthForSelf = F(c.E, "Health", c.Health);
            double ph = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Sum(kv => kv.Value.Amount);
            if (mine.Any(kv => kv.Value.Kind == KitEffectKind.Heal) || dsu > 0.001)
            {
                var hc = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Key).Distinct().ToList();
                string hk = hc.Count == 0 ? "(none predicted)" : hc.Count == 1 ? hc[0] : "(mixed)";
                Check(hk, "heal(support)", Math.Abs(dsu - ph) < Quant, "t" + t.Number + " dSupport " + dsu.ToString("0.###") + " predicted " + ph.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Key + "->" + kv.Value.Target + ":" + kv.Value.Amount.ToString("0.###") + "(" + kv.Value.Note + ")")) + "]");
            }
            c.Damage = dmg; c.Energy = en; c.Support = sup;
        }
        // shields on recipients (LunarStrike petrify shield)
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Shield))
        {
            Char tc; if (!chars.TryGetValue(kv.Value.Target, out tc)) continue;
            double sh = F(tc.E, "Shield", 0), ds = sh - tc.Shield;
            Measure(kv.Key + ": recipient Shield rise on the landing tick", ds);
            Check(kv.Key, "shield", Math.Abs(ds - kv.Value.Amount) < 0.01 || Math.Abs(sh - kv.Value.Amount) < 0.01 || (ds > 0 && ds <= kv.Value.Amount + 0.01), "t" + t.Number + " dShield " + ds + " shield " + sh + " predicted +" + kv.Value.Amount);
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
            if (ef.Kind == KitEffectKind.ApplyBuff && ef.Amount > 0 && m.Has("SlowFactor")) Check(kv.Key, "slowFactor:" + bname, Math.Abs(F(m, "SlowFactor", -1) - ef.Amount) < 0.006, "t" + t.Number + " recorded " + F(m, "SlowFactor", -1) + " predicted " + ef.Amount);
            if (ef.Kind == KitEffectKind.ApplyBuff && ef.Amount > 0 && m.Has("WeakenFactor")) Check(kv.Key, "weakenFactor:" + bname, Math.Abs(F(m, "WeakenFactor", -1) - ef.Amount) < 0.006, "t" + t.Number + " recorded " + F(m, "WeakenFactor", -1) + " predicted " + ef.Amount);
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
                    Measure(kv.Key + " knockback angle push vs script dir (deg)", RetailGeometry.AngleDeg(tp.Value - p0, ef.Direction));
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00"));
                }
            }
        }
        // recall: recorded Sirius-owned buff spawns nobody predicted (cast objects excluded)
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || CastObjects.Contains(e.TypeName)) continue;
            var tg = Ref(e, "Target"); if (tg.HasValue && !visible(tg.Value)) continue;
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + tg + "(" + (tg.HasValue ? CharType(chars, tg.Value) : "?") + ") ability " + abn);
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // unbuff: predicted RemoveBuff vs recorded removals (same type + target) this tick
        var usedR = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            var m = removedBy.Keys.FirstOrDefault(e => !usedR.Contains(e) && e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "removeBuff:" + Name(cat, kv.Value.TypeId), m != null, "t" + t.Number + " predicted removal of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target + " (" + kv.Value.Note + ")");
            if (m != null) usedR.Add(m);
        }
        foreach (var kv in removedBy.Where(x => x.Key.TypeId == D.AstralBuff))
        {
            EntityId champ; if (!owned.TryGetValue(Id(kv.Key), out champ)) continue;
            // removals on the beam's own end tick are the beam ending (not an exit)
            bool beamEnded = removedBy.Keys.Any(e => e.TypeName == "AstralBeamBuff" && owned.ContainsKey(Id(e)) && owned[Id(e)] == champ);
            if (beamEnded) { T.Add("AstralBuff (end kind)|beam ended", true); continue; }
            Check("AstralBuff", "removalRecall(beam exit)", usedR.Contains(kv.Key), "t" + t.Number + " recorded AstralBuff removal on " + Ref(kv.Key, "Target") + " payload " + string.Join(",", kv.Value.Record.Fields.Select(f => (f.Name ?? f.Hash.ToString()))));
        }
        // removals: RemoveSelf (scripted end) vs recorded removal this tick
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveSelf))
        {
            var rec = removedBy.Keys.FirstOrDefault(e => Id(e) == kv.Value.Target);
            Check(kv.Key, "removeSelf:" + kv.Value.Note, rec != null, "t" + t.Number + " predicted " + kv.Value.Note + " removal of " + kv.Value.Target + " not recorded this tick");
        }
        foreach (var e in spawnedBuffs.Where(x => x.TypeName == "Slow" && TypeRef(x, "AbilityType") == cat.Find("AstralBeamAbility").Id))
        {
            var tg = Ref(e, "Target"); if (!tg.HasValue) continue;
            var beam = live.Values.FirstOrDefault(l => l.Type == "AstralBeamBuff" && l.O != null && l.Owner == owned[Id(e)]);
            if (beam != null) Measure("AstralBeam: Gravity Slow spawn - beam spawn (ms) mod 250", (ctx.Now - beam.O.SpawnMillis) % 250);
            var ab = live.Values.FirstOrDefault(l => l.Type == "AstralBuff" && l.O != null && l.O.Target == tg.Value);
            int prev; if (SlowPrev.TryGetValue(tg.Value, out prev) && ctx.Now - prev < 400) Measure("AstralBeam: Gravity Slow interval on one target (ms)", ctx.Now - prev);
            SlowPrev[tg.Value] = ctx.Now;
        }
        // research: petrify end kind, Celestial Split arrival geometry
        foreach (var kv in removedBy.Where(x => x.Key.TypeId == D.Petrify))
            T.Add("LunarStrikePetrify (end kind)|" + (kv.Value.Record.Fields.Any(f => f.Hash == ShieldBroken) ? "shieldBroken" : kv.Value.Record.Fields.Any(f => f.Name == "Duration") ? "duration" : "other"), true);
        foreach (var kv in removedBy.Where(x => x.Key.TypeName == "ExtendedCelestialSplit" || x.Key.TypeName == "CelestialSplit"))
        {
            EntityId champ; Char oc; if (!owned.TryGetValue(Id(kv.Key), out champ) || !chars.TryGetValue(champ, out oc)) continue;
            var tp = Vec(kv.Key, "TargetPosition"); if (tp.HasValue) Measure("CelestialSplit: owner post-move pose - TargetPosition at removal (m)", V2.Dist(CurrentPos(oc), tp.Value));
        }
    }

    static bool SelfHealOnHealth = true;
    static readonly Dictionary<EntityId, int> SlowPrev = new Dictionary<EntityId, int>();
    static readonly Dictionary<EntityId, int> RoundMark = new Dictionary<EntityId, int>();
    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism (decision: script | promote | exception | generic | variant)
        new[]{"CrescentStrike","Strikes","script","melee hit list (Strikes); hit Damage 8 + EnergyGain 5 (vocabulary)"},
        new[]{"CrescentStrikeSecond","Strikes","script","as CrescentStrike (inherits every constant)"},
        new[]{"CrescentStrikeCharged","Strikes","script","melee hit list; hit Damage 24 + EnergyGain 5 + Weaken (WeakenDuration 3, WeakenFactor 0.5); Lethal/Saros/Debilitating/Crippling/SunBath rite hooks"},
        new[]{"SolarEnergy","Cast","script","Cast ChargedAbilitySpec (Rage=1 -> CrescentStrikeCharged, RageTickTime 8); kit progress: CelestialCycle 0.5*8 s per PrismaticStrike champion hit, SunriseFly Rage 3, LunarCharge/OrbitNew hooks"},
        new[]{"CrescentGale","Projectile","script","EX: generic flight; hit Damage 24 + Slow 0.3/2.2 s (vocabulary)"},
        new[]{"Sunlight","Strikes","script","throw landing (Strikes T8/T10): self+allies within Radius 1.4 + body heal 14; owner EnergyGain 6 once; Radiance/SunBath hooks"},
        new[]{"LunarStrike","Strikes","script","throw landing: enemies within Radius 1.9 + body: LunarStrikePetrify 3 s + Shield 20; EnergyGain 5 per champion; Lunatic RecastBuff 1.8 s on the cast"},
        new[]{"LesserLunarStrike","Strikes","script","Lunatic recast: LunarStrikeScript with DebuffDuration 2.2, Radius 1.5"},
        new[]{"LunarStrikePetrify","Effects","generic","Petrify CC fold; Shield granted by LunarStrikeScript; removal on shield break (-194620140) or Duration = BuffSystem"},
        new[]{"ExtendedCelestialSplit","Effects","script","CosmicReach variant: travel buff (Movement curve); arrival: enemies Radius 2.2 Damage 10+6 + Knockback 0.7/0.2, allies HealAmount 10 (+Sunwell 8), EnergyGain 5; Sunwell CD -4"},
        new[]{"CelestialSplit","Effects","script","as ExtendedCelestialSplit without the CosmicReach bonus (not cast in v410: CosmicReach equipped throughout)"},
        new[]{"CelestialRift","Effects","script","EX: CelestialSplitScript (Damage 14, HealAmount 14) - no v410 evidence"},
        new[]{"AstralBeamBuff","Strikes","script","beam channel: energy InitialEnergyCost 25 + EnergyCost 75 over Duration; AstralSelfBuff on owner; line Length 10 x Radius 0.4: AstralBuff on enter, removed on exit"},
        new[]{"AstralBuff","Effects","script","period Duration/TickCount 0.25 s: enemy Damage 40/20 + Gravity Slow 0.35/0.5 s, ally Healing 40/20"},
        new[]{"AstralSelfBuff","Effects","script","period 0.25 s: owner heal SelfHealing 20/20 while the beam touches someone"},
        new[]{"PrismaticStrikeChannel","Effects","script","at ImpactDelay 0.2 s: cone 2.4 m / 90 deg: Damage 18 + GradualSlow 1 s + Knockback 0.5/0.15; CelestialCycle +4 s Solar Energy per champion hit"},
        new[]{"SunriseTrance","Effects","script","Trance counter (Effects); trigger: EnergyGain 5"},
        new[]{"SunriseFly","Movement","script","TravelBuff (Movement exception); Rage 3 fills Solar Energy; arrival: allies within Radius 2.4 HealAmount 12; SunScreen/Illumination hooks"},
        new[]{"SunlightAreaSpell","Strikes","script","SunBath area: spawns SunlightSunbath1/2 (no v410 evidence)"},
        new[]{"SunScreenBuff","Effects","generic","shield Modification (Effects fold)"},
        new[]{"IlluminationBuff","Effects","generic","HealingFactor/DamageFactor Modification (Effects fold)"},
    };

    /// <summary>The other Sirius objects (coverage-map rows not driven by a kit script): decision and evidence.</summary>
    static readonly string[][] OtherObjects = {
        new[]{"CrescentStrikeAbility","Cast","generic, gated","cast gate 124/219 (chain timing open item, Cast stream)"},
        new[]{"CrescentStrikeSecondAbility","Cast","generic, gated","cast gate 44/136 (chain reset window, Cast stream)"},
        new[]{"CrescentStrikeChargedAbility","Cast","generic, gated","cast gate 85/98; charged selection 146/146 (ChargedAbilitySpec)"},
        new[]{"CrescentGaleAbility","Cast","generic, gated","cast gate 1/2"},
        new[]{"SunlightAbility","Cast","exception (Cast R9)","AbilityWithCharges parallel timers + SunlightCooldownBooster 0.8 s per hit (CooldownBoosterSpec); cast gate 153/190"},
        new[]{"SunlightCooldownBooster","Cast","generic","Cast CooldownBoosterSpec (CooldownBoost 0.8 s); family '(none)' = CooldownBooster component"},
        new[]{"LunarStrikeAbility","Cast","generic, gated","cast gate 55/66"},
        new[]{"LesserLunarStrikeAbility","Cast","generic, gated","Lunatic recast (Cast RecastSpec) 57/58"},
        new[]{"CelestialSplitAbility","Cast","generic, no evidence","replaced by ExtendedCelestialSplitAbility (CosmicReach) in every v410 round"},
        new[]{"ExtendedCelestialSplitAbility","Cast","exception (Sunwell)","cast gate 66/67; cooldown below the bound = Sunwell SunwellCooldownReduction 4 per hit (CelestialSplitScript emits ReduceCooldown)"},
        new[]{"CelestialRiftAbility","Cast","generic, no evidence",""},
        new[]{"AstralBeamAbility","Cast","exception (energy)","SubtractEnergy False: the channel charges 25 + 75 (AstralBeamScript); cast gate 14/17"},
        new[]{"PrismaticStrikeAbility","Cast","generic, gated","cast gate 18/27"},
        new[]{"PrismaticStrike","Movement","exception (Movement)","Dash, curve starts slightly negative (movement gate registry); no script residue"},
        new[]{"SunriseAbility","Cast","generic, gated","cast gate 47/53"},
        new[]{"SunriseDaybreakAbility","Cast","generic, no evidence","Daybreak recast (Cast RecastSpec)"},
        new[]{"SunriseDaybreakFly","Movement","script (variant), no evidence","SunriseFlyScript"},
        new[]{"DaybreakRecastBuff","Cast","generic (RecastBuff), no evidence","Cast RecastSpec window from DaybreakUpgrade"},
        new[]{"SunlightSunbath1","Strikes","script (variant), no evidence","SunlightScript (Healing 14, no energy)"},
        new[]{"SunlightSunbath2","Strikes","script (variant), no evidence","SunlightScript (Healing 6, no energy)"},
        new[]{"SunbathBuff","Effects","script hook, no evidence","granted by CrescentStrikeChargedScript (SunBath), consumed by SunlightScript"},
        new[]{"MoonlightBuff","Cast","generic (charges), no evidence","Moonlight rite: Sunlight MaxCharges/ChargesRestored (Cast AbilityWithCharges)"},
        new[]{"GravityUpgrade","Rites","script, gated","AstralBuffScript: Slow 0.35 / 0.5 s per damage period (rows AstralBuff buff:Slow)"},
        new[]{"CosmicReachUpgrade","Rites","script, gated","slot swap to ExtendedCelestialSplitAbility (Rites) + BonusDamage 6 in CelestialSplitScript (rows ExtendedCelestialSplit damage)"},
        new[]{"LunaticUpgrade","Rites","script, gated","RecastBuff 1.8 s on the LunarStrike cast (rows LunarStrike buff:RecastBuff); recast ability = Cast RecastSpec"},
        new[]{"CelestialCycleUpgrade","Rites","script, gated","+ChargeUp*RageTickTime = 4 s Solar Energy per PrismaticStrike champion hit (rows PrismaticStrikeChannel rage:CelestialCycle)"},
        new[]{"SunwellUpgrade","Rites","script, partial","SunwellHealing +8 on split heals (heal rows); SunwellCooldownReduction 4 = ReduceCooldown (not scored: cooldowns are not synced)"},
        new[]{"LunarChargeUpgrade","Rites","script, no evidence","LunarStrikeScript ChargeProgress 0.25*8 s per hit"},
        new[]{"MoonStoneUpgrade","Rites","script, no evidence","LunarStrikeScript petrify +BonusDuration 0.5; CooldownReduction 2.5 = Rites library"},
        new[]{"MoonlightUpgrade","Rites","generic, no evidence","Cast charges (MaxCharges 5 / ChargesRestored 2)"},
        new[]{"OrbitNewUpgrade","Rites","script, no evidence","CelestialSplitScript Rage 3 on hit"},
        new[]{"SarosSlashUpgrade","Rites","script, no evidence","CrescentStrikeChargedScript +BonusDamage 2; SarosSlashFactor recharge share unmodelled"},
        new[]{"SarosCycleUpgrade","Rites","open, no evidence","SarosCycleFactor 0.3 (Solar Energy recharge factor): no evidence, not modelled"},
        new[]{"LethalSlashUpgrade","Rites","script, no evidence","CrescentStrikeChargedScript +DamageBonus 6"},
        new[]{"CripplingSlashUpgrade","Rites","script, no evidence","CrescentStrikeChargedScript BuffType 1 s"},
        new[]{"DebilitatingSlashUpgrade","Rites","script, no evidence","CrescentStrikeChargedScript Weaken +0.5 s, +0.1 factor (private run evidence: outputs/Sirius - Saros and Debilitating Slash native encounter.json)"},
        new[]{"SunBathUpgrade","Rites","script, no evidence","SunbathBuff on the charged swing; next Sunlight becomes SunlightAreaSpell"},
        new[]{"RadianceUpgrade","Rites","script, no evidence","SunlightScript SelfHealing 8 when an ally is healed"},
        new[]{"IlluminationUpgrade","Rites","script, no evidence","SunriseFlyScript IlluminationBuff on healed allies"},
        new[]{"SunScreenUpgrade","Rites","script, no evidence","SunriseFlyScript shield 16 + SunScreenBuff on healed allies"},
        new[]{"DaybreakUpgrade","Rites","generic (Cast recast), no evidence","Cast RecastSpec (SunriseDaybreakAbility, 1.5 s)"},
    };

    static readonly string[] Findings = {
        "v410 Astronomer recordings: 261124-053721 (4 champion entities) and 261124-060238 (5); 796 indexed v410 ability releases (the gate sees 939 Sirius-folder object spawns carrying an AbilityType); one rite set throughout: Gravity, CosmicReach, Lunatic, CelestialCycle, Sunwell.",
        "Solar Energy: every Rage 0->1 is explained by RageTickTimer reaching RageTickTime 8 (81), a kit progress event (16: SunriseFly Rage, CelestialCycle) or the round start (6, host SetChargedReady on PreRoundPhase/ElevatorPhase removal). Every RageTickTimer jump > 0.5 s is a predicted kit progress (CelestialCycle +4 s = ChargeUp 0.5 x 8 per PrismaticStrike champion hit; SunriseFly Rage 3 fills it).",
        "Sunlight heals ONE primary target: the nearest self/ally (centre distance to TargetPosition) within Radius 1.4 + body (Support rises by one heal when two allies are inside). Owner energy = floor(EnergyGain 6 x effective heal / Healing 14), the HealingPotion rule; remaining misses are heals cut by a healing-received modifier (10.5 = 14 x 0.75).",
        "LunarStrike / LesserLunarStrike: enemy champions within Radius + body get LunarStrikePetrify (DebuffDuration 3 / 2.2) and a ShieldAmount 20 shield; the petrify ends on shield break (-194620140, 19) or Duration (15). Living objects (RiteOfBonesObject) and targets already petrified by the same owner (MaxPerOwnerOnTarget 1) get nothing, not even energy. Lunatic RecastBuff (1.8 s) spawns on every LunarStrike cast (64/64).",
        "Celestial Split (Extended, CosmicReach): arrival damage Damage 10 + CosmicReach BonusDamage 6 = 16 and EnergyGain 5 per enemy within Radius 2.2 + body of TargetPosition; no Knockback spawns despite BuffType 39 (0 of 60 predicted). The owner ends within 0.12 m (p90) of TargetPosition.",
        "Astral Beam: InitialEnergyCost 25 on the spawn tick, then EnergyCost 75 x frame / Duration 2.5 per tick (1129/1138 ticks within 1 energy). Hit test from beam spawn + 1 on pre-move poses: thick line owner -> owner + Direction x Length 10, half width Radius 0.4 + target SpellCollisionRadius; entries 37/40, exits one tick late in 11/29 (open).",
        "AstralBuff ticks with TickOnImpact spacing k x Duration/(TickCount-1) = 0.263 s (look-ahead, k=0 on spawn+1) and once more on its removal; each tick deals Damage 40 per second x elapsed since LastDamageTime (heals allies Healing 40/s) and Gravity spawns a Slow 0.35 / 0.5 s (150/154). The exit tick measures elapsed time up to the previous world tick.",
        "AstralSelfBuff heals Sirius SelfHealing 20/s x elapsed on the same schedule while the beam touches someone; this self heal is not credited to his Support stat (scored on Health rises).",
        "PrismaticStrikeChannel hits at age >= ImpactDelay 0.2 s without look-ahead (6 ticks): cone Radius 2.4 / Angle 90 from the owner: Damage 18, GradualSlow (BuffDuration 1), Knockback 0.5 m / 0.15 s.",
        "SunriseTrance trigger (TriggerBuff SunriseFly spawn on the removal tick) gives EnergyGain 5 (24/24); SunriseFly heals allies within Radius 2.4 of the owner at arrival HealAmount 12 (26/26) and its Rage 3 refills Solar Energy at the spawn.",
        "Unpredicted Energy rises of 5 every 17 ticks before the fight starts (pre-round phases) and +25 orb pickups are not kit effects (rows '(none predicted)|energy').",
    };
    static readonly string[] LibraryRequests = {
        "KitApi: a KitEffectKind for Solar Energy / Rage progress (e.g. ChargeProgress with Amount = seconds or Rage points); today the kit emits ReduceCooldown on the charged ability type with Note 'ChargeProgress:<source>' and the host must map it to AbilitySystem.AddChargedProgress.",
        "KitApi: a KitEffectKind.EnergyCost (or allow negative Energy explicitly) for channel drains (AstralBeam InitialEnergyCost + EnergyCost over Duration); today the kit emits Energy with a negative Amount.",
        "KitApi: an object query (IKitContext.ObjectsOwnedBy / KitObject lookup) so AstralSelfBuff can read its beam's live targets; today the kit keeps a static per-owner registry (AstralBeamScript.InBeam).",
        "Build: DataHost.Kits.Sirius.dll compiles its own copy of Kits/KitApi.cs (as every kit build does); a host loading several kits needs KitApi in one shared assembly.",
        "Cast: ChargedAbilitySpec should accept host progress events from kits (CelestialCycle / LunarCharge ChargeUp x RageTickTime, SunriseFly / OrbitNew Rage) and SarosCycle's SarosCycleFactor once evidence exists.",
        "Movement: SunriseFly's IsReturnTrip second leg and PrismaticStrike's curve remain Movement exceptions; CelestialSplit's travel (PositionCurve, Start->Target over the synced Duration) needs a TravelBuff-like path in Movement (the kit only scores the arrival).",
        "Effects/Trance: the host must report the counter trigger to SunriseTranceScript.OnRemoved with reason 'Triggered' (the gate infers it from the SunriseFly spawn).",
    };
    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        foreach (var row in KitTable)
        {
            var keys = T.C.Keys.Where(k => k.StartsWith(row[0] + "|", StringComparison.Ordinal)).ToList();
            int n = keys.Sum(k => T.C[k][0]), p = keys.Sum(k => T.C[k][1]);
            var checks = keys.ToDictionary(k => k.Substring(row[0].Length + 1), k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = n == 0 ? "no v410 checks" : 100.0 * p / n >= 95 ? (row[2] == "generic" ? "generic, gated" : "scripted, gated") : (row[2] == "generic" ? "generic, partial" : "scripted, partial");
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p }, { "rate", Rate(p, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(28) + " " + row[2].PadRight(9) + " " + (Rate(p, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key + " " + kv.Value)));
        }
        foreach (var k in T.C.Keys.Where(k => !KitTable.Any(r => k.StartsWith(r[0] + "|", StringComparison.Ordinal))))
            Out.WriteLine("  other " + k + " " + T.C[k][1] + "/" + T.C[k][0]);
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = SiriusKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(SiriusKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        Func<string, bool> scored = k => !k.StartsWith("(") && !k.Contains("(end kind)") && !k.Contains("(gain source)");
        int tn = T.C.Where(kv => scored(kv.Key)).Sum(kv => kv.Value[0]), tp = T.C.Where(kv => scored(kv.Key)).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Sirius kit scripts (dataserver/Kits/Sirius; retail folder Characters\\Astronomer) replay-seeded against every v410 recording with an Astronomer. Effects predicted by the scripts are compared with the recorded server on the same tick. Melee hit lists use the recorded TargetsHit (scored separately against the Strikes Melee component); throws land on the recorded removal tick (Strikes landing gated for Sunlight/LunarStrike); flights use the Projectile component on the recorded spawn seed." },
            { "replays", replays }, { "measuredSwitches", measured }, { "totals", new Dictionary<string, object> { { "checks", tn }, { "pass", tp }, { "rate", Rate(tp, tn) } } },
            { "kitTable", table }, { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "decision", r[2] }, { "evidence", r[3] } }).ToList() }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "Rows starting '(' are not scored: '(not visible to the recorder)' predictions, '(none predicted)' / '(mixed)' stat rises, '(Solar Energy already charged)' progress while Rage was 1. '(end kind)' and '(gain source)' rows are counts. recall:* rows count recorded Sirius-owned buff spawns explained by a prediction on the same tick." } };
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
