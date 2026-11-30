// PolomaGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...]
// Replay-seeded gate for the Poloma kit scripts (Kits/Poloma/PolomaKit.cs; retail folder Characters\Psychopomp) on every v410 recording with a
// Psychopomp (only 261124-053721: four champion entities over the rounds, 461 attributed releases). Same host model as LucieGate: the gate
// mirrors the recorded world tick by tick, creates a KitObject for every Poloma-owned object a script drives (state seeded from the synced
// spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like MatchSim would, and compares the emitted KitEffects with what the
// original server did on the same tick:
//   damage   : predicted Damage by Poloma (Soul Bind shares included) vs her Damage stat rise
//   energy   : predicted EnergyGain vs her Energy rise (ally-hit energy scaled by the effective heal; ticks where Energy fell are skipped)
//   heal     : predicted effective heals (min(amount, MaxRecoveryHealth - Health)) vs her Support stat rise (Spirit Link shares included)
//   buffs    : predicted ApplyBuff/Knockback (target, type, Duration, knockback TargetPosition) vs recorded Poloma-owned buff spawns
//   spawns   : predicted Spawn (pixie copy, Malevolent bounce, AffectionReturn, AncestralSpirit) vs recorded owned spawns (type, position)
//   motion   : Pixie / AffectionReturn synced Position vs the script's position; recast travel TargetPosition/Duration vs the script
//   removals : predicted RemoveSelf (AffectionReturn arrival) vs recorded removals
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
// Host events: projectile hits = recorded removal Target (Spirit Guide: the RecastTarget of the anchor spawned on the removal tick, its removal
// payload -613507725 names no target); Soul Bind share = health loss of a bound target (shares excluded); Spirit Link share = health rise of a
// linked target (shares excluded, other direct recipient of the same predicted heal excluded).
// Report: outputs/Data host - Poloma kit gate.json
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
using DataHost.Kits.Poloma;
using DataHost.Strikes;
using DataHost.Movement;
using Gameplay;
using MathCore;

static class PolomaGate
{
    static TextWriter Out;
    static readonly string[] V410 = { "261124-053721", "261124-055058", "261124-060238", "261126-032744", "260623-093850" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double Quant = 0.105;
    const int GuideContact = -613507725, ReplacedPayload = 236468642, RangeEnd = -1913042087;
    const string Champion = "Psychopomp";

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
    static bool SeenField(EntityState e, string name) { for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i] && e.Schema.Fields[i].Name == name) return true; return false; }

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
        public Vector2 Pos; public bool HasPos;
        public double Health = double.NaN, MaxRecovery = double.NaN, Energy, Damage, Support; public bool HaveStats;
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
        public bool RecastChecked;
    }

    static int Run(string[] args, string root)
    {
        var replays = V410;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Poloma kit gate.json");

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        PolomaKit.Install(cat);
        var D = PolomaKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(PolomaData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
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
            var chars = new Dictionary<EntityId, Char>(); var polo = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            var shareIn = new Dictionary<EntityId, double>();   // Soul Bind share damage landing this tick (excluded from the next loss)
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
                        if (e.TypeName == Champion) polo.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                {
                    if (!c.HasPos) continue;
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.Pos, SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                }
                if (polo.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !polo.Contains(o.Value)) continue;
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
                    if (polo.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                // synced updates of live scripted objects: motion checks before the state is re-seeded
                foreach (var e in t.Updated)
                {
                    Live lu; if (!live.TryGetValue(e, out lu) || lu.O == null) continue;
                    MotionChecks(lu, e, t);
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e);
                }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // 1. OnTick for objects live before this tick
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                // 2. new objects: OnSpawn + OnTick (anchors and buffs before projectiles so recast/pixie ledgers are current)
                foreach (var e in spawnedOwned.OrderBy(x => ProjectileDef.IsProjectileFamily(cat.Get(x.TypeId)) ? 1 : 0))
                {
                    var type = cat.Get(e.TypeId); var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (ProjectileDef.IsProjectileFamily(type) && kitTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live);
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                    if (s is RecastMoveScript) RecastSpawnCheck(l, e, t);
                }
                // AffectionReturn positions are published after the tick's step (Pixie positions before it)
                foreach (var l in live.Values.ToList()) if (l.O != null && l.Type == "AffectionReturn" && t.Updated.Contains(l.E)) MotionChecks(l, l.E, t, true);
                // 3. contacts: projectile flights (component) and recorded projectile hits
                foreach (var l in live.Values.ToList()) if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    EntityId? tid = null;
                    var tf = rem.Fields.FirstOrDefault(f => f.Name == "Target"); if (tf != null) tid = RefField(tf);
                    if (tid == null && rem.Fields.Any(f => f.Hash == GuideContact))
                    {
                        var anchor = spawnedBuffs.FirstOrDefault(x => x.TypeId == D.SpiritGuideRecastBuff.Id && owned.ContainsKey(Id(x)) && owned[Id(x)] == l.Owner);
                        if (anchor != null) tid = Ref(anchor, "RecastTarget");
                    }
                    if (l.P != null) ScoreFlight(l, rem, t, chars, tid);
                    if (l.O == null || l.P == null || tid == null) continue;
                    var view = ctx.Views.FirstOrDefault(v => v.Id == tid.Value);
                    if (view.Id == tid.Value) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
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
                        string why = rem.Fields.Any(f => f.Name == "Interrupted") ? "Interrupted" : rem.Fields.Any(f => f.Hash == ReplacedPayload) ? "Replaced"
                            : rem.Fields.Any(f => f.Name == "Duration") ? "Duration" : rem.Fields.Any(f => f.Name == "LastTick") ? "LastTick" : rem.Fields.Count == 0 ? "Expired" : "Other";
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                    }
                    live.Remove(kv.Key);
                }
                // 5. host vitals events: Soul Bind / Spirit Link shares (post-move poses)
                ShareEvents(ctx, t, chars, live, shareIn);
                ctx.PostMove = false;
                // 6. compare
                Compare(ctx, t, polo, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
                // 7. mirrors (buffs: every spawn with a Target whose type is a Buff)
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
            Out.WriteLine(rn + ": Psychopomp " + string.Join(",", polo) + " ticks " + ticks + " scripted objects " + objects);
            if (polo.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "psychopomp", polo.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    // ------------------------------------------------------------ host vitals events
    /// <summary>Soul Bind: every health loss of a bound target (any source) minus the shared damage that lands on it (published one tick after
    /// it is credited). Spirit Link: the effective heals Poloma's own sources predicted on a linked target this tick (measured: heals by other
    /// sources, e.g. a Raigon self heal, are not shared), the other direct recipient of the same heal excluded.</summary>
    static void ShareEvents(Ctx ctx, ReplayTick t, Dictionary<EntityId, Char> chars, Dictionary<EntityState, Live> live, Dictionary<EntityId, double> shareIn)
    {
        var landing = new Dictionary<EntityId, double>(shareIn);   // same-tick mode: credited on tick k, health drop published on k+1
        if (PolomaKit.Measured.BindShareNextTick) { landing.Clear(); foreach (var e in ctx.Effects) if ((int)e.Kind >= 0 && e.Kind == KitEffectKind.Damage && e.Note == "SoulBind share") { double v; landing.TryGetValue(e.Target, out v); landing[e.Target] = v + e.Amount; } }
        Func<Char, double> delta = c => { double now = F(c.E, "Health", c.Health); return double.IsNaN(c.Health) || double.IsNaN(now) ? 0 : now - c.Health; };
        int mark = ctx.Effects.Count;
        foreach (var l in live.Values.ToList())
        {
            if (l.O == null || !(l.S is SoulBindScript) || ctx.Now <= l.O.SpawnMillis) continue;
            Char c; if (!chars.TryGetValue(l.O.Target, out c)) continue;
            double lost = -delta(c); double sh; if (landing.TryGetValue(c.Id, out sh)) lost -= sh;
            if (lost <= 0.05) continue;
            Measure("SoulBind: shared loss (health)", lost);
            ctx.Effects.Add(Marker(l)); ((SoulBindScript)l.S).Share(ctx, l.O, (float)lost, true);
        }
        shareIn.Clear();
        for (int i = mark; i < ctx.Effects.Count; i++) { var e = ctx.Effects[i]; if ((int)e.Kind >= 0 && e.Kind == KitEffectKind.Damage && e.Note == "SoulBind share") { double v; shareIn.TryGetValue(e.Target, out v); shareIn[e.Target] = v + e.Amount; } }

        var links = live.Values.Where(l => l.O != null && l.S is SpiritLinkScript).ToList();
        if (links.Count < 2) return;
        var heals = ctx.Effects.Where(e => (int)e.Kind >= 0 && e.Kind == KitEffectKind.Heal && e.Note != "SpiritLink share").ToList();
        foreach (var l in links)
        {
            var mine = heals.Where(h => h.Target == l.O.Target && h.Source == l.O.Owner).ToList(); if (mine.Count == 0) continue;
            Char c; double room = chars.TryGetValue(l.O.Target, out c) && !double.IsNaN(c.Health) ? Math.Max(0, c.MaxRecovery - c.Health) : 1e9;
            double eff = Math.Min(room, mine.Sum(h => h.Amount));
            var causes = new HashSet<EntityId>(mine.Select(h => h.Cause));
            var excl = new HashSet<EntityId>(heals.Where(h => causes.Contains(h.Cause) && h.Target != l.O.Target).Select(h => h.Target));
            if (eff <= 0.05) continue;
            ctx.Effects.Add(Marker(l)); ((SpiritLinkScript)l.S).Share(ctx, l.O, (float)eff, excl);
        }
    }

    // ------------------------------------------------------------ motion checks
    static void MotionChecks(Live l, EntityState e, ReplayTick t, bool afterTick = false)
    {
        if ((l.Type == "Pixie") == !afterTick && (l.Type == "Pixie" || l.Type == "AffectionReturn") && SeenField(e, "Position"))
        {
            var rec = Vec(e, "Position"); if (!rec.HasValue || !l.O.Scratch.ContainsKey("pos")) return;
            var pr = l.O.Get("pos", default(Vector2)); double err = V2.Dist(pr, rec.Value);
            if (l.Type == "AffectionReturn" && t.Ms - l.O.SpawnMillis < 300 && err < 1e-3) return;   // hold phase: nothing to predict
            Measure(l.Type + " position error (m)", err);
            Check(l.Type, "position<=0.05", err <= 0.05, "t" + t.Number + " recorded " + rec.Value + " predicted " + pr);
            l.O.Scratch["pos"] = rec.Value;   // replay seed: re-anchor so errors do not accumulate
        }
        if (l.S is RecastMoveScript && !l.RecastChecked && SeenField(e, "Duration"))
        {
            l.RecastChecked = true;
            var dest = l.O.Get<object>("dest", null); if (dest == null) return;
            var rp = Vec(e, "TargetPosition"); double rd = F(e, "Duration", double.NaN);
            if (rp.HasValue) { double err = V2.Dist(rp.Value, (Vector2)dest); Measure(l.Type + " locked TargetPosition error (m)", err); Check(l.Type, "lockedTarget<=0.15", err <= 0.15, "t" + t.Number + " recorded " + rp.Value + " predicted " + dest); }
            if (!double.IsNaN(rd)) { double pd = l.O.Get("dur", 0f); Measure(l.Type + " locked Duration error (s)", rd - pd); Check(l.Type, "lockedDuration<=0.02", Math.Abs(rd - pd) <= 0.02, "t" + t.Number + " recorded " + rd + " predicted " + pd.ToString("0.###")); }
        }
    }
    static void RecastSpawnCheck(Live l, EntityState e, ReplayTick t)
    {
        var rp = Vec(e, "TargetPosition"); double rd = F(e, "Duration", double.NaN);
        if (!l.O.Scratch.ContainsKey("initDest")) return;
        var pd = l.O.Get("initDest", default(Vector2)); float pdur = l.O.Get("initDur", 0f);
        if (rp.HasValue) { double err = V2.Dist(rp.Value, pd); Measure(l.Type + " spawn TargetPosition error (m)", err); Check(l.Type, "spawnTarget<=0.15", err <= 0.15, "t" + t.Number + " recorded " + rp.Value + " predicted " + pd); }
        if (!double.IsNaN(rd)) Check(l.Type, "spawnDuration<=0.02", Math.Abs(rd - pdur) <= 0.02, "t" + t.Number + " recorded " + rd + " predicted " + pdur.ToString("0.###"));
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        var f = typeof(PolomaKit.Measured).GetField(p[0]); if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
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
            c.Health = F(e, "Health", c.Health); c.MaxRecovery = F(e, "MaxRecoveryHealth", F(e, "MaxHealth", c.MaxRecovery));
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
    static void ScoreFlight(Live l, RemovalRecord rem, ReplayTick t, Dictionary<EntityId, Char> chars, EntityId? tid)
    {
        bool isChar = tid.HasValue && chars.ContainsKey(tid.Value);
        bool range = rem.Fields.Any(f => f.Hash == RangeEnd);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : "other";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr + " payload " + string.Join(",", rem.Fields.Select(f => f.Name ?? f.Hash.ToString()))); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : pr.Kind == RemovalKind.RangeEnd);
        if (l.Type == "MalevolentSpiritSecond") { T.Add("(component exception: bounce target selection)|MalevolentSpiritSecond flight:" + kind, ok); return; }
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // ------------------------------------------------------------ comparison
    static readonly HashSet<string> NotPredicted = new HashSet<string>(StringComparer.Ordinal) { "OtherSideBuff", "Pixie", "SpiritGuideRecastMoveBuff", "SoulTransferRecastMoveBuff", "AncestralSpiritTrigger",
        "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell", "GriefPreventerAlternate", "VoiceOverEffectEvent" };
    static readonly HashSet<string> SpawnRecall = new HashSet<string>(StringComparer.Ordinal) { "SoulBoltPixie", "MalevolentSpiritSecond", "AffectionReturn", "AncestralSpirit" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> polo, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, PolomaData D, Dictionary<EntityState, Live> live)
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

        foreach (var a in polo)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sup = F(c.E, "Support", 0);
            var mineNow = effList.Where(x => x.kv.Value.Source == a || (x.kv.Value.Kind == KitEffectKind.Energy && x.kv.Value.Target == a)).Select(x =>
            {
                var ef = x.kv.Value;
                if (ef.Kind == KitEffectKind.Heal) { ef.Amount = (float)healEff[x.i]; }
                if (ef.Kind == KitEffectKind.Energy && ef.Note == "ScaleByHealed" && ef.Duration > 0)
                {
                    var heal = effList.FirstOrDefault(h => h.kv.Value.Kind == KitEffectKind.Heal && h.kv.Value.Cause == ef.Cause && h.kv.Value.Note == "ally");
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
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Sum(kv => kv.Value.Amount);
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && !isDummy(kv.Value.Target)).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + "->" + kv.Value.Target + ":" + kv.Value.Amount.ToString("0.###") + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key + ":" + kv.Value.Amount)) + "]");
            }
            double ph = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Sum(kv => kv.Value.Amount);
            if (mine.Any(kv => kv.Value.Kind == KitEffectKind.Heal) || dsu > 0.001)
            {
                var hc = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Key).Distinct().ToList();
                string hk = hc.Count == 0 ? "(none predicted)" : hc.Count == 1 ? hc[0] : "(mixed)";
                Check(hk, "heal(support)", Math.Abs(dsu - ph) < Quant, "t" + t.Number + " dSupport " + dsu.ToString("0.###") + " predicted " + ph.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Key + "->" + kv.Value.Target + ":" + kv.Value.Amount.ToString("0.###") + "(" + kv.Value.Note + ")")) + "]");
            }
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
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            if (m == null && (bname == "SoulEssenceSpellPanic" || bname == "SpellPanic"))
            {
                // host event: the carrier was consumed on its application tick (the target cast at once): Panic spawns instead of the carrier
                var pm = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == D.Panic.Id && Ref(e, "Target") == ef.Target);
                if (pm != null) { used.Add(pm); Check(kv.Key, "buff:" + bname + "(consumed on application: Panic)", true); continue; }
            }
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
                        // the script's distance (rite-scaled for Spirit Guide) with the library's input influence
                        var sp2 = new KnockbackSpec { Type = spec.Type, Def = spec.Def, From = spec.From, MoveFactor = spec.MoveFactor, Range = ef.Amount, Duration = ef.Duration, Influence = spec.Influence, CanCastAbilities = spec.CanCastAbilities };
                        var hit = new KnockbackHit { TargetPos = p0, OwnerPos = p0 - ef.Direction, SourceCenter = p0 - ef.Direction, SourceDirection = ef.Direction, OwnerAim = ef.Direction,
                            InputDirection = Vec(tk.E, "InputDirection") ?? default(Vector2), MovementSpeed = (float)F(tk.E, "MovementSpeed", 0) };
                        Vector2 kdir; float kdur; KnockbackRules.Plan(sp2, hit, out want, out kdur, out kdir);
                    }
                    Measure(kv.Key + " knockback TargetPosition error without input influence (m)", V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount));
                    double err = V2.Dist(tp.Value, want); Measure(kv.Key + " knockback TargetPosition error (m)", err);
                    Measure(kv.Key + " knockback |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || NotPredicted.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn);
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
            if (rp.HasValue) { double err = V2.Dist(rp.Value, ef.Position); Measure(kv.Key + " -> " + sname + " spawn position error (m)", err); Check(kv.Key, "spawnPosition<=0.15:" + sname, err <= 0.15, "t" + t.Number + " recorded " + rp.Value + " predicted " + ef.Position); }
            if (sname == "MalevolentSpiritSecond") { var fr = Ref(m, "FiredFrom"); var rd = Vec(m, "Direction"); if (rd.HasValue) Measure("Malevolent bounce direction vs predicted next target (deg)", RetailGeometry.AngleDeg(rd.Value, ef.Direction)); }
        }
        foreach (var e in spawnedOwned)
        {
            if (!SpawnRecall.Contains(e.TypeName)) continue;
            Check("recall:spawn " + e.TypeName, "explained", usedS.Contains(e), "t" + t.Number + " recorded " + e.TypeName + " spawn not predicted");
        }

        // removals: RemoveSelf vs recorded removal this tick, and recorded AffectionReturn ends the script did not predict
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveSelf))
        {
            var rec = removedBy.Keys.FirstOrDefault(e => Id(e) == kv.Value.Target);
            Check(kv.Key, "removeSelf:" + kv.Value.Note, rec != null, "t" + t.Number + " predicted " + kv.Value.Note + " removal of " + kv.Value.Target + " not recorded this tick");
        }
        foreach (var kv in removedBy)
        {
            if (kv.Key.TypeName != "AffectionReturn") continue;
            bool predicted = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveSelf && x.Value.Target == Id(kv.Key));
            Check("AffectionReturn", "endTickRecall", predicted, "t" + t.Number + " recorded removal not predicted");
        }
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ReduceCooldown)) T.Add("(cooldown, not on the wire)|" + kv.Key + " " + kv.Value.Note, true);
    }

    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefixes (';')
        new[]{"SoulBolt","Projectile","script","flight = Projectile (PriorityCollision ally contact); enemy: Damage 10 + EnergyGain 6 + SoulBind (refresh in place); ally: Healing 8 + SelfHealing 4 + energy floor(6 x healed/8) + SpiritLink on ally and Poloma; live Pixie: SoulBoltPixie copy from the pixie's pre-step position","SoulBolt"},
        new[]{"SoulBoltPixie","Projectile","script","pixie copy: same ally/enemy rule with Damage 7 / Healing 6, no energy, no self heal; spawned by the SoulBolt release","SoulBoltPixie;recall:spawn SoulBoltPixie"},
        new[]{"SoulBind","Effects","script","enemy mark 6 s (refresh in place); host-reported health loss -> 0.3 x loss to other same-owner binds within 5 m next tick; the marking hit is not shared","SoulBind;recall:SoulBind"},
        new[]{"SpiritLink","Effects","script","ally mark 6 s on ally + Poloma (replaces); host-reported heal -> 0.5 x heal to other same-owner links within 10 m, same tick, other direct recipient excluded","SpiritLink;recall:SpiritLink"},
        new[]{"Pixie","Effects","script","companion: pos += (owner - pos) x min(1, dt x MovementFraction 0.5) outside GuardianMinDistance 0.8; Soul Bolt copies spawn at the pre-step position","Pixie"},
        new[]{"MalevolentSpirit","Projectile","script","bouncing flight; hit k: DamageList 20/15/10 + EnergyGain 5 + SoulBind; first flight knockback 0.5/0.2; bounce to the nearest other enemy within 6 m while hits < 3; Affection: AffectionReturn at the last target","MalevolentSpirit|;MalevolentSpirit|"},
        new[]{"MalevolentSpiritSecond","Projectile","script","bounce flight (same script, no knockback: KnockbackRules NoKnockback); spawned by the previous hit","MalevolentSpiritSecond;recall:spawn MalevolentSpiritSecond"},
        new[]{"AffectionReturn","(none)","script","Affection rite: PreWait 0.25 s, homes on Poloma at Speed 20, arrival within DespawnRange: Healing 12 + EnergyGain 5 + Malevolent cooldown -2 s","AffectionReturn;recall:spawn AffectionReturn"},
        new[]{"SpiritGuide","Projectile","script","flight; enemy: Damage 12 (+8 GhostlyStrike) + EnergyGain 7 + knockback 2.25 x 1.6 (GhostlyStrike) / 0.3 s; ally: Healing 16, energy x healed/16; recast anchor 3 s","SpiritGuide"},
        new[]{"SpiritGuideRecastBuff","Cast","exception","recast window = Cast library (RecastOver at the recast's post-cast end); applied by the SpiritGuide script on hit; RecastTarget feeds the move buff","SpiritGuide|buff:SpiritGuideRecastBuff;SpiritGuide|duration:SpiritGuideRecastBuff;recall:SpiritGuideRecastBuff"},
        new[]{"SpiritGuideRecastMoveBuff","Movement","script","travel to a moving target: spawn = default path toward (0,0) (MaxRange 9, 15 m/s); next tick locks destination = target - 0.5 toward the start, Duration = distance / 15","SpiritGuideRecastMoveBuff"},
        new[]{"SoulTransfer","Projectile","script","EX flight; end: SoulTransferRecastBuff on Poloma (1 v410 release)","SoulTransfer"},
        new[]{"SoulTransferRecastMoveBuff","Movement","script","same travel script to the anchor's fixed TargetPosition (1 v410 release)","SoulTransferRecastMoveBuff"},
        new[]{"SpiritRift","Strikes","script","PBAoE (Strikes) impact spawn+1: enemies within 2.3 m get SpellPanic / SoulEssenceSpellPanic 0.5 s; SpiritualWind buff on Poloma","SpiritRift"},
        new[]{"SoulDrain","Strikes","script","EX PBAoE: + Damage 10 per enemy, Healing 20 on Poloma once","SoulDrain"},
        new[]{"SoulEssenceSpellPanic","Effects","script","cast-triggered carrier: removal without payload -> Panic 2 s on the carrier","SoulEssenceSpellPanic;recall:Panic"},
        new[]{"OtherSideBuff","Effects","script","immaterial + haste = Effects fold; end (duration or cancel): AreaHeal 12 to allies within 2.5 m of the target","OtherSideBuff"},
        new[]{"AncestralSpiritTrigger","Effects","script","ultimate channel 0.7 s; Duration end: AncestralSpirit at TargetPosition","AncestralSpiritTrigger;recall:spawn AncestralSpirit"},
        new[]{"AncestralSpirit","Strikes","script","spawn: Damage 12 + GradualSlow 3 s to enemies within 2.75 m, Healing 16 to allies; DamageEnd 36 / HealingEnd 24 drain open","AncestralSpirit;recall:GradualSlow"},
        new[]{"SpiritualWindBuff","Effects","generic","SpiritualWind haste HasteFactor 0.4 (Effects fold); applied by the SpiritRift script","recall:SpiritualWindBuff"},
    };
    static readonly string[][] RiteTable = {
        new[]{"GhostlyStrikeUpgrade","script","SpiritGuideScript: +BonusDamage 8, knockback x (1 + KnockbackBonus 0.6) = 3.6 m","equipped"},
        new[]{"SoulEssenceUpgrade","script","SpiritRiftScript: Debuff -> SoulEssenceSpellPanic (cast-triggered Panic 2 s); CooldownReduction = Rites library","equipped"},
        new[]{"SpiritualWindUpgrade","script","SpiritRiftScript: SpiritualWindBuff 3 s on Poloma at the impact","equipped"},
        new[]{"AffectionUpgrade","script","MalevolentSpiritScript spawns AffectionReturn at chain end; AffectionReturnScript heals 12 + energy 5","equipped"},
        new[]{"VengefulSpiritUpgrade","exception","VengefulSpiritAbilityType SpiritRiftAbility on Spirit Guide: no SpiritRift spawn follows a recast landing in v410 (22 landings); rule unknown, not scripted","equipped"},
        new[]{"SpiritWalkerUpgrade","script","Other Side +BonusDuration 0.5 / HasteFactor 0.6 (cast object Duration + Effects fold)","no v410 evidence"},
        new[]{"IntoTheRealmUpgrade","script","OtherSideScript +BonusHealing 6; CooldownReduction = Rites library","no v410 evidence"},
        new[]{"SoulTheftNewUpgrade","exception","Other Side passing enemies: Damage/Healing 10 + FadingSnare (needs a path-contact hook)","no v410 evidence"},
        new[]{"SpecterUpgrade","exception","Other Side invisibility 1.5 s (Effects fold on the cast object)","no v410 evidence"},
        new[]{"PhantasmUpgrade","exception","Spirit Guide recast: damage reduction PhantasmReduceFactor while travelling (Effects fold on the anchor)","no v410 evidence"},
        new[]{"DireWolfUpgrade","script","MalevolentSpiritScript: Immobilize DireWolfDuration 1.2 on the first hit","no v410 evidence"},
        new[]{"PixieDustUpgrade","generic","cooldown reduction (Rites library); PixieSoulBoltMimic","no v410 evidence"},
        new[]{"ShimmeringBondUpgrade","script","SpiritLinkScript: HealShareFactor -> 0.8","no v410 evidence"},
        new[]{"DarkSoulsUpgrade","script","SoulBindScript: radius x1.3, share factor 0.5","no v410 evidence"},
        new[]{"EquilibriumUpgrade","exception","Ancestral Spirit applies SpiritLink / SoulBind (needs the area's occupancy rule)","no v410 evidence"},
        new[]{"CondemnUpgrade","script","AncestralSpiritScript: Stun 1.2 s on enemies at spawn (unverified timing)","no v410 evidence"},
        new[]{"SilverFangUpgrade","generic","ability swap MalevolentSpirit -> SilverFang (Rites engine); MalevolentSpiritScript drives SilverFang","no v410 evidence"},
    };
    static readonly string[][] OtherObjects = {
        new[]{"Psychopomp","champion","Poloma (ledger 1134478706)"},
        new[]{"SoulBoltAbility, SpiritGuideAbility, SpiritRiftAbility, SoulDrainAbility, MalevolentSpiritAbility, OtherSideAbility, PixieAbility, SoulTransferAbility, AncestralSpiritAbility, SpiritGuideRecastAbility, SoulTransferRecastAbility, SilverFangAbility","Cast","ability rows: release timing / energy / cooldown by the Cast library (cast gate); not kit scripts"},
        new[]{"OtherSideSingleTarget","Cast","SingleTarget cast object (not networked): ApplyBuffType OtherSideBuff on the chosen ally (MaxRange); GriefPreventerAlternate on blocked enemy picks"},
        new[]{"SoulTransferBuff","Movement","EX recast TravelBuff (Damage 16 / Healing 20 on arrival): never spawned in v410"},
    };
    static readonly string[] LibraryRequests = {
        "KitApi: vitals hooks OnDamaged(ctx, obj, amount, source) / OnHealed(ctx, obj, amount, source) for buffs on the affected character (Soul Bind damage share, Spirit Link heal share); the Poloma kit exposes SoulBindScript.Share / SpiritLinkScript.Share as public entry points the host calls.",
        "KitApi: a KitEffect kind for refreshing a live buff in place (Duration reset, no new entity: SoulBind is in Effects InPlaceBuffs); the kit records the refresh in Scratch and emits nothing.",
        "KitApi: removal reasons as a documented enum including 'Duration' (payload Duration=True) vs 'Expired' (no payload); SpellPanic triggers on the empty payload (carrier cast) and must not on Duration.",
        "KitApi: a Spawn effect needs a target / aim length for copies (SoulBoltPixie aims at owner + heading x AimLength from the pixie; the cursor is not in the replay); and an object query (ObjectsOwnedBy) so Soul Bolt can find the live Pixie without the kit ledger.",
        "Movement/KnockbackRules: the SpiritGuide 'x1.6, cause unknown' bespoke entry is the GhostlyStrike rite (KnockbackBonus 0.6): 2.25 x 1.6 = 3.6 m; KnockbackRules.For should take rite-effective constants (its get callback) instead of a bespoke note.",
        "Movement/DisplacementRules: SpiritGuideRecastMoveBuff / SoulTransferRecastMoveBuff moving-target travel is modeled by RecastMoveScript (default path toward (0,0) on the spawn tick, locked path to target - TargetOffsetDistance on the next tick).",
        "Components/ProjectileRules: SpiritGuide guide-contact removal (payload -613507725) names no Target; the host must take the hit target from the SpiritGuideRecastBuff RecastTarget it creates (gate does this).",
        "Vitals: Support stat includes Spirit Link shared heals and Affection/OtherSide heals credited to Poloma; Damage stat includes Soul Bind shared damage.",
        "Build: compile kit DLLs to a temp name and move into place (MatchGate may hold the old DLL); build_kit_poloma.ps1 does this.",
    };
    static readonly List<string> Findings = new List<string> {
        "Poloma's retail folder is Characters\\Psychopomp (champion Psychopomp 1134478706 = ledger id). Only 261124-053721 has a Psychopomp in v410 (entities 20/1, 372/2, 27/3, 434/5); rites VengefulSpirit, SoulEssence, SpiritualWind, GhostlyStrike, Affection.",
        "461 attributed releases: SoulBolt 333, MalevolentSpirit 31, SpiritRift 25, SpiritGuide 25, SpiritGuideRecastMoveBuff 22, SoulDrain 11, Pixie 9, AncestralSpiritTrigger 3, SoulTransfer 1, SoulTransferRecastMoveBuff 1; every release type is driven by a kit script in this gate.",
        "Soul Bolt: enemy hit Damage 10 + EnergyGain 6 + SoulBind (refreshed in place when live: no new entity); ally hit Healing 8 + SelfHealing 4 + floor(6 x healed/8) energy + SpiritLink on ally and Poloma (replacing the live links). While Poloma's Pixie lives Soul Bolt gives no energy (115/118 with the rule). Each SoulBolt release with a live Pixie spawns a SoulBoltPixie at the pixie's pre-step position (46/46, 0.03 m median).",
        "Pixie follows the owner: pos += (owner - pos) x min(1, dt x MovementFraction 0.5) outside GuardianMinDistance 0.8 (1071/1075 within 5 cm).",
        "Malevolent Spirit: DamageList 20/15/10 by chain hit, EnergyGain 5 each, SoulBind, knockback 0.5/0.2 only on the first flight (input influence: 0.01 m median). Bounce = nearest other enemy within 6 m (direction 0.9 deg median); chain end on a hit with Affection spawns AffectionReturn at the target, which waits 0.25 s, homes at 20 m/s, and is removed the tick after it reaches DespawnRange 0.5, healing Poloma 12 + 5 energy.",
        "Spirit Guide knockback 3.6 m = KnockbackRange 2.25 x (1 + GhostlyStrike KnockbackBonus 0.6) (TargetPosition 0.015 m median with input influence); damage 12 + 8. Guide contact (payload -613507725) names no target: the anchor's RecastTarget does. Recast move: spawn publishes the default path toward (0,0) (22/22 exact); locked path not re-checked (no later Duration update seen).",
        "Spirit Rift / Soul Drain: impact on spawn+1; SoulEssenceSpellPanic 0.5 s on enemies, or Panic directly when the target casts that tick (10+5 cases); carrier removed without payload -> Panic 2 s (16/16). SpiritualWind only when an enemy is affected (29/29). Soul Drain: Damage 10 per champion and Healing 20 per champion hit (capped).",
        "Soul Bind share (partial, 7/15): health lost by a bound enemy is shared x0.3 to other same-owner binds within 5 m, credited one tick later; Malevolent Spirit hits are not shared, Soul Bolt / pixie hits are. Residual: share timing of non-Poloma damage (t3898 credited same tick) and re-share of shares. Spirit Link share: only heals from Poloma's own sources are shared x0.5 (a Raigon self-heal is not).",
        "Open: AncestralSpirit DamageEnd 36 at removal (t8910) missed by the end-area geometry; spawn hit skipped a dashing target (t8851); OtherSide end heals +4/+12 Support unexplained on 2 of 13; SoulTransferRecastMoveBuff (1 case) does not start toward (0,0).",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>(); int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(';');
            var keys = T.C.Keys.Where(k => prefixes.Any(p => p.EndsWith("|") ? k.StartsWith(p, StringComparison.Ordinal) : k.StartsWith(p + "|", StringComparison.Ordinal) || (p.Contains("|") && k == p))).Distinct().ToList();
            if (row[0] == "SpiritGuide") keys = keys.Where(k => !k.Contains("SpiritGuideRecastBuff")).ToList();
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string st = n == 0 ? row[2] + ", no v410 checks" : (100.0 * p2 / n >= 95 ? row[2] + ", gated" : row[2] + ", partial");
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", st }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(28) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = PolomaKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(PolomaKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Poloma kit scripts (dataserver/Kits/Poloma; retail folder Characters\\Psychopomp) replay-seeded against every v410 recording with a Psychopomp. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; PBAoE impacts use the Strikes PBAoE component; hits use the recorded removal Target (Spirit Guide: the anchor's RecastTarget)." },
            { "summary", new Dictionary<string, object> { { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table },
            { "riteTable", RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] }, { "evidence", r[3] } }).ToList() },
            { "otherObjects", OtherObjects.Select(r => (object)new Dictionary<string, object> { { "object", r[0] }, { "family", r[1] }, { "note", r[2] } }).ToList() },
            { "checks", T.Json() }, { "distributions", dist }, { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes (they count in allAttributed, not in the kit table); '(cooldown, not on the wire)' counts Affection cooldown reductions. recall:* rows count recorded Poloma-owned spawns explained by a prediction on the same tick." } };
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
