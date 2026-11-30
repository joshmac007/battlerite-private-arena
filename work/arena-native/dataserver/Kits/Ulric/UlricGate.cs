// UlricGate.exe [gameRoot] [out.json|-] [--replays a,b] [--replays-dir <dir>[,<dir>]] [--variant name=value ...]
// 2026-11-30: reads every v409 AND v410 recording with the champion (v410 with the retail schema NetworkSchema.Default) plus any
// --replays-dir folder (e.g. a friend's recordings of the same matches: a recording of a match already counted replaces it only when its
// client played this champion, otherwise it is dropped; Kits/Tools/GateEvidence.cs). Report summary.byVersion = v409 / v410 / combined.
// Statements below that say "no v410 recording" predate this; the v410 evidence notes are in the report findings and dataserver/README.md.
// Replay-seeded gate for the Ulric kit scripts (Kits/Ulric/UlricKit.cs) on every v410 recording with a Paladin (Ulric; retail folder
// Characters\Paladin, champion type id 1455985392 = the ledger champion). 261124-060238 (PRIVATE, 5 Paladin entities, 362 attributed
// releases, rites EnchantedWeapon/Penitence/LightsEmbrace/Halo/HolyFire) and 261126-032744 (TRAINING, 57 releases, no loadout).
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Ulric-owned object a script drives
// (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like MatchSim would, and compares the
// emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Ulric vs his Damage stat rise (dummy targets: dummy Health drop)
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted effective heals (min(amount, MaxRecoveryHealth - Health) per recipient) vs his Support stat rise
//   shield   : predicted Shield grant vs the recipient's Shield rise (exact without incoming enemy damage, else consistent)
//   buffs    : predicted ApplyBuff (target, type) vs recorded Ulric-owned buff spawns on that target this tick (+ Duration)
//   knockback: predicted Knockback vs recorded spawn (type, Duration exact, TargetPosition distance)
//   spawn    : predicted Spawn (type, count) vs recorded Ulric-owned spawns of that type this tick (waves, LawBringer, Aegis throw)
//   recall   : recorded Ulric-owned buff / spawn objects explained by a prediction on the same tick
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
// Hit inputs (the host's component events): melee = recorded TargetsHit (Strikes gate); projectiles = recorded removal Target; piercing
// DivineShieldProjectile and Crusade = growth of the synced Targets list; Intervene = HitPlayer / HitEnemy turning true (nearest ally /
// enemy to the owner's post-move pose); AegisOfValor = removal payload Hit, target = enemy nearest the AegisOfValorInAirSpell spawned at
// the hit; DivineShield blocks = synced ShieldStacks increments.
// Report: outputs/Data host - Ulric kit gate.json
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
using DataHost.Kits.Ulric;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class UlricGate
{
    static TextWriter Out;
    static readonly string[] V410 = { "261124-053721", "261124-055058", "261124-060238", "261126-032744", "260623-093850" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, BlockedPayload = 1826388739;
    const string Champion = "Paladin";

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
    static List<EntityId> IdList(EntityState e, string f) { var it = e.GetItems(f); var l = new List<EntityId>(); if (it == null) return l; foreach (var x in it) { if (x == null) continue; var id = ParseId(x.ToString()); if (id.HasValue) l.Add(id.Value); } return l; }
    static List<EntityId> Hits(EntityState e) { return IdList(e, "TargetsHit"); }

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

    // ------------------------------------------------------------ mirrors
    sealed class Char
    {
        public EntityState E; public EntityId Id; public int Team; public float Radius = 0.5f;
        public Vector2 Pos, PrevPos; public bool HasPos, HasPrev; public Vector2? Aim;
        public double Health = double.NaN, MaxRecovery = double.NaN, Energy, Damage, Support, DmgStat = double.NaN, ShieldStat; public bool HaveStats;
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
        /// <summary>Buffs whose Duration ends this tick (removal payload Duration) are gone before the tick's hits (measured: Aegis expiry tick).</summary>
        public HashSet<EntityId> Expiring = new HashSet<EntityId>();
        public IEnumerable<KitBuffView> BuffsOn(EntityId t) { List<KitBuffView> l; return Buffs.TryGetValue(t, out l) ? l.Where(b => !Expiring.Contains(b.Id)) : Enumerable.Empty<KitBuffView>(); }
        public bool TryPosition(EntityId id, out Vector2 p) { Char c; p = default(Vector2); if (!Chars.TryGetValue(id, out c)) return false; if (PostMove && c.E.Movement != null && c.E.Movement.HasPosition) { p = c.E.Movement.Position; return true; } if (c.HasPos) { p = c.Pos; return true; } return false; }
        public Vector2? AimOf(EntityId c) { Vector2 v; return Aim.TryGetValue(c, out v) ? v : (Vector2?)null; }
        public void Emit(KitEffect e) { Effects.Add(e); }
    }
    sealed class Live
    {
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Projectile P; public EntityId Owner;
        public HashSet<EntityId> Seen; public bool HitEnemy, HitPlayer; public int Stacks;
    }

    static NetworkSchema LoadV409(string dataDir)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return NetworkSchema.LoadClient(dataDir, new NetworkSchemaOptions { GameplayVersion = 409 }); }
            catch (IOException ex) { if (attempt > 40) throw; Out.WriteLine("v409 schema busy (" + ex.Message.Split('\n')[0].Trim() + "), retrying"); System.Threading.Thread.Sleep(2000); }
        }
    }

    static int Run(string[] args, string root)
    {
        string[] replays = null; GateEvidence.ParseArgs(args);   // default: every v409/v410 recording with a Paladin (was the 5 v410 recordings)
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        string dataDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--data") dataDir = args[i + 1];
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--replays-dir" || args[i - 1] == "--data" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Ulric kit gate.json");

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        UlricKit.Install(cat);
        UlricKit.ApplyOwnModifiers = true;   // the gate runs scripts without the host, so the kit applies its own damage/heal multipliers
        var D = UlricKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(UlricData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var replayInfo = new List<object>();

        var files = GateEvidence.Find(root, GateEvidence.ChampionId(cat, Champion), replays);
        Out.WriteLine("v409+v410 recordings with a Paladin: " + files.Count);
        foreach (var file in files)
        {
            var rn = Path.GetFileNameWithoutExtension(file);
            GateEvidence.Version = GateEvidence.MetaOf(file).Version;
            // v409 recordings decode with dataserver/data/v409 (gameplay identical; only SharedSeason* types differ), v410 with the retail schema
            var fschema = GateEvidence.SchemaFor(GateEvidence.Version, () => LoadV409(dataDir));
            var hdr = ReplayReader.ReadHeader(file); Rec = rn;
            MapGeometry map = null;
            try { map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12"); map.SetCollision(MapGeometry.SpawnBlock, false); } catch (Exception ex) { Out.WriteLine(rn + ": map " + hdr.Map + ": " + ex.GetBaseException().Message + ", skipped"); continue; }
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, fschema).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, fschema);
            var chars = new Dictionary<EntityId, Char>(); var ulric = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();   // object -> Ulric champion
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
                        if (e.TypeName == Champion) ulric.Add(c.Id);
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                if (ulric.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !ulric.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner"); var dir = Vec(e, "Direction");
                    if (o != null && ulric.Contains(o.Value) && dir.HasValue && V2.Len(dir.Value) > 0.1f) ctx.Aim[o.Value] = V2.Norm(dir.Value);
                }
                foreach (var f in ulric) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue) ctx.Aim[f] = fc.Aim.Value; }

                // --- observations this tick
                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    EntityId champ;
                    if (o != null && ulric.Contains(o.Value)) champ = o.Value;
                    else if (o != null && owned.TryGetValue(o.Value, out champ)) { }
                    else if (o == null && kitTypes.Contains(e.TypeId) && Ref(e, "Target") != null && ulric.Contains(Ref(e, "Target").Value)) champ = Ref(e, "Target").Value; // pickup buffs (AegisOfValorBuff) carry no Owner
                    else continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;
                ctx.Expiring.Clear();
                foreach (var r in t.Removed) if (r.Final != null && HideExpiring && r.Record.Fields.Any(f => f.Name == "Duration")) ctx.Expiring.Add(Id(r.Final));

                ctx.Effects.Clear(); ctx.PostMove = false;
                // 1. OnTick for objects live before this tick (state updates seeded first)
                foreach (var e in t.Updated) { Live lu; if (live.TryGetValue(e, out lu) && lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i] && e.Schema.Fields[i].Name != "ShieldStacks") Seed(lu.O.State, e.Schema.Fields[i].Name, e); }
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnTick(ctx, l.O); }
                // 2. new objects: OnSpawn + OnTick
                foreach (var e in spawnedOwned)
                {
                    var type = cat.Get(e.TypeId); var s = KitRegistry.Get(e.TypeId);
                    var champ = owned[Id(e)];
                    if (ProjectileDef.IsProjectileFamily(type) && kitTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live);
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i] && e.Schema.Fields[i].Name != "ShieldStacks") Seed(ko.State, e.Schema.Fields[i].Name, e);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++; LastCauseType[ko.Id] = type;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts (host events)
                var inAir = spawnedOwned.Where(e => e.TypeName == "AegisOfValorInAirSpell").ToList();
                foreach (var l in live.Values.ToList())
                {
                    if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                    if (l.O == null) continue;
                    bool touched = t.Spawned.Contains(l.E) || t.Updated.Contains(l.E);
                    if (!touched) continue;
                    // melee hit lists, piercing / dash Targets lists
                    string listField = MeleeDef.IsMelee(l.O.Type) ? "TargetsHit" : l.E.Has("Targets") && (l.Type == "DivineShieldProjectile" || l.Type == "Crusade") ? "Targets" : null;
                    if (listField != null)
                    {
                        if (l.Seen == null) l.Seen = new HashSet<EntityId>();
                        foreach (var tid in IdList(l.E, listField))
                        {
                            if (!l.Seen.Add(tid)) continue;
                            var view = ctx.Views.FirstOrDefault(v => v.Id == tid); if (view.Id != tid) continue;
                            if (!t.Spawned.Contains(l.E)) Measure(l.Type + " list hit after spawn (ticks)", (t.Ms - l.O.SpawnMillis) / 34.0);
                            ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
                        }
                    }
                    // Intervene contacts: HitPlayer / HitEnemy turning true
                    if (l.Type == "Intervene" || l.Type == "InterveneExtended")
                    {
                        // measured: HitPlayer = any champion contact (set with HitEnemy on enemy impacts); ally contact = HitPlayer without HitEnemy
                        bool he = F(l.E, "HitEnemy", 0) != 0, hp = F(l.E, "HitPlayer", 0) != 0;
                        if (he && !l.HitEnemy) Contact(ctx, l, chars, false);
                        else if (hp && !l.HitPlayer && !he) Contact(ctx, l, chars, true);
                        l.HitPlayer = hp; l.HitEnemy = he;
                    }
                    // Divine Shield blocks: ShieldStacks increments
                    if (l.Type == "DivineShieldBuff")
                    {
                        { var rows = chars.Values.Where(x => x.Team == l.O.Team && !double.IsNaN(x.Health) && F(x.E, "Health", x.Health) - x.Health > 0.05).Select(x => (x.Id == l.Owner ? "self" : "ally") + " +" + (F(x.E, "Health", x.Health) - x.Health).ToString("0.#") + " d" + V2.Dist(CurrentPos(x), CurrentPos(chars[l.Owner])).ToString("0.0")).ToList();
                          if (rows.Count > 0 || (int)F(l.E, "ShieldStacks", 0) != l.Stacks) Probe.Add(Rec + " t" + t.Number + " age " + (t.Ms - l.O.SpawnMillis) + " shield " + l.O.Id + " stacks " + l.Stacks + "->" + (int)F(l.E, "ShieldStacks", 0) + " " + string.Join("; ", rows)); }
                        int st = (int)F(l.E, "ShieldStacks", 0);
                        while (l.Stacks < st)
                        {
                            l.Stacks++;
                            var view = ctx.Views.FirstOrDefault(v => v.Id == l.Owner);
                            ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
                        }
                        l.O.State["ShieldStacks"] = l.Stacks;
                    }
                }
                foreach (var kv in removedBy)
                {
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    var rem = kv.Value.Record;
                    if (l.P != null) ScoreFlight(l, rem, t, chars);
                    if (l.O == null) continue;
                    // piercing / dash lists: last growth arrives with the removal (Final state, LastTargetHit payload)
                    if (l.Type == "DivineShieldProjectile" || l.Type == "Crusade")
                    {
                        if (l.Seen == null) l.Seen = new HashSet<EntityId>();
                        var ids = IdList(kv.Key, "Targets"); var lt = rem.Fields.FirstOrDefault(f => f.Name == "LastTargetHit"); var lid = lt != null ? ParseId(lt.Value.ToString()) : null; if (lid.HasValue) ids.Add(lid.Value);
                        foreach (var tid in ids)
                        {
                            if (!l.Seen.Add(tid)) continue;
                            var view = ctx.Views.FirstOrDefault(v => v.Id == tid); if (view.Id != tid) continue;
                            Measure(l.Type + " hit seeded on the removal tick", 1);
                            ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, view.Position);
                        }
                    }
                    if (l.Type == "AegisOfValor")
                    {
                        if (!rem.Fields.Any(f => f.Name == "Hit")) continue;
                        var ia = inAir.FirstOrDefault(e => owned[Id(e)] == l.Owner); var at = ia != null ? Vec(ia, "StartPosition") : null;
                        if (!at.HasValue) { Check("AegisOfValor", "hitPoint(seed)", false, "t" + t.Number + " no AegisOfValorInAirSpell spawn"); continue; }
                        var view = ctx.Views.Where(v => v.Team != l.O.Team && !v.IsDead).OrderBy(v => V2.Dist(CurrentPos(chars[v.Id]), at.Value)).FirstOrDefault();
                        if (view.Id.IsNone) continue;
                        Measure("AegisOfValor hit: target distance to the in-air spawn (m)", V2.Dist(CurrentPos(chars[view.Id]), at.Value));
                        ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, at.Value);
                        continue;
                    }
                    if (l.P == null || l.P.Def.Piercing) continue;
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
                    Live l; if (!live.TryGetValue(kv.Key, out l)) continue;
                    if (l.O != null)
                    {
                        var rem = kv.Value.Record;
                        string why = rem.Fields.Any(f => f.Hash == WallPayload) ? "Wall" : rem.Fields.Any(f => f.Name == "Interrupted") ? "Interrupted" : rem.Fields.Any(f => f.Hash == ReplacedPayload) ? "Replaced"
                            : rem.Fields.Any(f => f.Hash == BlockedPayload) ? "Blocked" : rem.Fields.Any(f => f.Name == "LastTick") ? "LastTick" : rem.Fields.Count == 0 ? "Expired" : "Other";
                        Measure(l.Type + " removal reason " + why, 1);
                        if (l.Type == "HolyLight") HolyLightProbe(l, chars, t);
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, ulric, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
                // 6. mirrors
                foreach (var r in t.Removed)
                {
                    if (r.Final == null) continue; KitBuffView bv;
                    if (buffEnt.TryGetValue(r.Final, out bv)) { buffEnt.Remove(r.Final); List<KitBuffView> lst; if (buffs.TryGetValue(bv.Target, out lst)) lst.RemoveAll(x => x.Id == bv.Id); }
                }
                foreach (var e in t.Spawned)
                {
                    var tg = Ref(e, "Target"); if (tg == null || !e.Has("Duration")) continue;
                    var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0) };
                    buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                }
                Advance(chars, t);
            }
            Out.WriteLine(rn + ": Paladin " + string.Join(",", ulric) + " ticks " + ticks + " scripted objects " + objects);
            if (ulric.Count > 0) GateEvidence.Used(file, GateEvidence.Version);
            if (ulric.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "paladin", ulric.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    /// <summary>Diagnostic: per HolyLight landing, every ally's edge distance (|pose - TargetPosition| - Radius - body) and whether its Health rose.</summary>
    static void HolyLightProbe(Live l, Dictionary<EntityId, Char> chars, ReplayTick t)
    {
        var tp = l.O.State.Vec("TargetPosition"); float r = l.O.Type.Single("Radius");
        var rows = new List<string>(); int inside = 0, rose = 0;
        foreach (var c in chars.Values.Where(x => x.Team == l.O.Team && !x.Dead && x.HasPos).OrderBy(x => V2.Dist(x.Pos, tp)))
        {
            double edge = V2.Dist(c.Pos, tp) - r - c.Radius, edgePost = V2.Dist(CurrentPos(c), tp) - r - c.Radius;
            double dh = F(c.E, "Health", c.Health) - c.Health; bool full = c.Health >= c.MaxRecovery - 0.05;
            string who = c.Id == l.Owner ? "self" : "ally";
            if (edge <= 0) inside++; if (dh > 0.05) rose++;
            if (!full) Measure("HolyLight " + who + (dh > 0.05 ? " healed" : " not healed") + " edge pre-move (m)", edge);
            rows.Add(who + " edge " + edge.ToString("0.00") + "/" + edgePost.ToString("0.00") + " dH " + dh.ToString("0.#") + (full ? " full" : ""));
        }
        Measure("HolyLight recipients with Health rise per landing", rose);
        if (inside > 1 && false) Probe.Add(Rec + " t" + t.Number + " HolyLight: " + string.Join("; ", rows));
    }
    static readonly List<string> Probe = new List<string>();
    static bool HideExpiring = true;

    /// <summary>Intervene contact event: nearest ally (HitPlayer) or enemy (HitEnemy) to the owner's post-move pose.</summary>
    static void Contact(Ctx ctx, Live l, Dictionary<EntityId, Char> chars, bool ally)
    {
        Char oc; if (!chars.TryGetValue(l.Owner, out oc)) return;
        var p = CurrentPos(oc);
        var best = ctx.Views.Where(v => v.Id != l.Owner && (ally ? v.Team == l.O.Team : v.Team != l.O.Team) && !v.IsDead && chars.ContainsKey(v.Id) && chars[v.Id].HasPos)
            .OrderBy(v => V2.Dist(CurrentPos(chars[v.Id]), p)).FirstOrDefault();
        if (best.Id.IsNone) return;
        Measure("Intervene " + (ally ? "ally" : "enemy") + " contact: owner gap post-move (m)", V2.Dist(CurrentPos(chars[best.Id]), p));
        ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, best, best.Position);
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        if (p[0] == "SelfHealExcluded") { SelfHealExcluded = p.Length < 2 || p[1] == "1"; return; }
        if (p[0] == "HideExpiring") { HideExpiring = p.Length < 2 || p[1] == "1"; return; }
        if (p[0] == "EnergyRound") { EnergyRound = p.Length < 2 || p[1] == "1"; return; }
        var f = typeof(UlricKit.Measured).GetField(p[0]);
        if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    static KnockbackSpec SpecFor(Dictionary<EntityState, Live> live, KitEffect ef)
    {
        RetailType src = null;
        foreach (var l in live.Values) if (l.O != null && l.O.Id == ef.Cause) { src = l.O.Type; break; }
        if (src == null) src = LastCauseType.ContainsKey(ef.Cause) ? LastCauseType[ef.Cause] : null;
        if (src == null) return null;
        foreach (var v in KnockbackRules.Variants(src)) if (v.Type != null && v.Type.Id == ef.TypeId && Math.Abs(v.Range - ef.Amount) < 1e-3) return v;
        var b = KnockbackRules.For(src); return b != null && b.Type != null && b.Type.Id == ef.TypeId ? b : null;
    }
    static readonly Dictionary<EntityId, RetailType> LastCauseType = new Dictionary<EntityId, RetailType>();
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
            c.DmgStat = F(e, "Damage", c.DmgStat); c.Health = F(e, "Health", c.Health); c.MaxRecovery = F(e, "MaxRecoveryHealth", F(e, "MaxHealth", c.MaxRecovery)); c.ShieldStat = F(e, "Shield", 0);
            c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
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
        bool pierceEnd = l.P.Def.Piercing && rem.Fields.Any(f => f.Name == "LastTargetHit");
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range || pierceEnd ? "rangeEnd" : "other";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : pr.Kind == RemovalKind.RangeEnd || pr.Kind == RemovalKind.Pierce);
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // ------------------------------------------------------------ comparison
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) { "Intervene", "InterveneExtended", "Crusade", "DivineShieldBuff", "SmiteBuff", "LawBringerLeap",
        "AegisOfValorBuff", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell" };
    /// <summary>Owned non-buff objects created by a script's Spawn effect (scored by spawn/recall).</summary>
    static readonly HashSet<string> SpawnObjects = new HashSet<string>(StringComparer.Ordinal) { "DivineShieldProjectile", "LawBringerProjectile", "AegisOfValorInAirSpell" };
    const double Quant = 0.105;
    static bool SelfHealExcluded = false, EnergyRound = false;   // Damage / Support / Shield stats are synced at 0.1 precision

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> ulric, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, UlricData D, Dictionary<EntityState, Live> live)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<EntityId, bool> isDummy = id => { Char x; return chars.TryGetValue(id, out x) && x.Dummy; };

        // effective heal per recipient this tick: min(sum, MaxRecoveryHealth - Health) on the previous tick's values
        var eff = effects.ToList();
        foreach (var g in eff.Select((kv, i) => new { kv, i }).Where(x => x.kv.Value.Kind == KitEffectKind.Heal).GroupBy(x => x.kv.Value.Target).ToList())
        {
            Char tc; double room = chars.TryGetValue(g.Key, out tc) && !double.IsNaN(tc.MaxRecovery) && !double.IsNaN(tc.Health) ? Math.Max(0, tc.MaxRecovery - tc.Health) : 1e9;
            foreach (var x in g) { var ef = x.kv.Value; double a = Math.Min(room, ef.Amount); room -= a; Measure("heal capped fraction", ef.Amount > 0 ? a / ef.Amount : 1); ef.Amount = (float)a; eff[x.i] = new KeyValuePair<string, KitEffect>(x.kv.Key, ef); }
        }

        // energy scaled by the effective heal of the named recipient (same cause)
        for (int i = 0; i < eff.Count; i++)
        {
            var ef = eff[i].Value;
            if (ef.Kind == KitEffectKind.Energy && ef.Note != null && ef.Note.StartsWith("ScaleByHealed:") && ef.Duration > 0)
            {
                var parts = ef.Note.Split(':'); var rid = new EntityId(int.Parse(parts[1]), int.Parse(parts[2]));
                double healed = eff.Where(x => x.Value.Kind == KitEffectKind.Heal && x.Value.Cause == ef.Cause && x.Value.Target == rid).Sum(x => (double)x.Value.Amount);
                double raw = ef.Amount * healed / ef.Duration; Measure("energy by heal: raw value", raw);
                ef.Amount = (float)(EnergyRound ? Math.Floor(raw + 0.5) : Math.Floor(raw + 1e-6)); eff[i] = new KeyValuePair<string, KitEffect>(eff[i].Key, ef);
            }
            // training dummies that never take damage (ArenaInvinciDummy, ArenaRangeDummy): the attacker's Damage stat does not rise
            Char tc; if (ef.Kind == KitEffectKind.Damage && chars.TryGetValue(ef.Target, out tc) && (tc.E.TypeName == "ArenaInvinciDummy" || tc.E.TypeName == "ArenaRangeDummy"))
            { T.Add("(invulnerable training dummy)|" + eff[i].Key + " damage", true); ef.Amount = 0; eff[i] = new KeyValuePair<string, KitEffect>(eff[i].Key, ef); }
        }
        eff = eff.Where(x => !(x.Value.Kind == KitEffectKind.Damage && x.Value.Amount == 0)).ToList();

        foreach (var a in ulric)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0), sup = F(c.E, "Support", 0);
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.Support = sup; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy, dsu = sup - c.Support;
            var mine = c.Pending.Concat(eff.Where(kv => kv.Value.Source == a)).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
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
                Check(dk, "damage", Math.Abs(dd - pd) < Quant, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + "->" + kv.Value.Target + "(" + CharType(chars, kv.Value.Target) + "):" + kv.Value.Amount + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - c.Energy));
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01, "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key + ":" + kv.Value.Amount)) + "] heals " + string.Join(",", mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal).Select(kv => kv.Value.Target + ":" + kv.Value.Amount.ToString("0.##"))));
            }
            // measured: heals on Ulric himself credit his Support stat too (Intervene favor: Support +18 = 9 self + 9 ally)
            Func<KitEffect, bool> supportHeal = ef => ef.Kind == KitEffectKind.Heal && (ef.Target != a || !SelfHealExcluded);
            double ph = mine.Where(kv => supportHeal(kv.Value)).Sum(kv => kv.Value.Amount);
            var selfHeals = mine.Where(kv => kv.Value.Kind == KitEffectKind.Heal && kv.Value.Target == a).ToList();
            if (selfHeals.Count > 0)
            {
                double dh = F(c.E, "Health", c.Health) - c.Health, want = selfHeals.Sum(kv => kv.Value.Amount);
                double incoming = chars.Values.Where(x => x.Team != c.Team && !double.IsNaN(x.DmgStat)).Sum(x => Math.Max(0, F(x.E, "Damage", x.DmgStat) - x.DmgStat));
                string sk = selfHeals.Select(kv => kv.Key).Distinct().Count() == 1 ? selfHeals[0].Key : "(mixed)";
                if (incoming < 0.001) Check(sk, "heal(self health)", Math.Abs(dh - want) < Quant, "t" + t.Number + " dHealth " + dh.ToString("0.###") + " predicted " + want.ToString("0.###"));
                else T.Add("(self heal under enemy damage)|" + sk, true);
            }
            if (mine.Any(kv => supportHeal(kv.Value)) || dsu > 0.5)
            {
                var hc = mine.Where(kv => supportHeal(kv.Value)).Select(kv => kv.Key).Distinct().ToList();
                string hk = hc.Count == 0 ? "(none predicted)" : hc.Count == 1 ? hc[0] : "(mixed)";
                // shields absorbed also credit Support: a rise above the heal with a live Ulric shield is consistent
                bool shieldLive = chars.Values.Any(x => x.Team == c.Team && ctx.BuffsOn(x.Id).Any(b => b.Owner == a && (b.TypeId == D.HaloShield.Id || b.TypeId == D.SanctuaryShield.Id)) || ctx.BuffsOn(x.Id).Any(b => b.TypeId == D.AegisBuff.Id && x.Id == a));
                bool ok = Math.Abs(dsu - ph) < Quant || (shieldLive && dsu >= ph - Quant);
                if (hc.Count == 0 && shieldLive) T.Add("(support from absorbed shield)|" + "rise", true);
                else Check(hk, shieldLive ? "heal(support, shield live)" : "heal(support)", ok, "t" + t.Number + " dSupport " + dsu.ToString("0.###") + " predicted " + ph.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => supportHeal(kv.Value)).Select(kv => kv.Key + "->" + kv.Value.Target + ":" + kv.Value.Amount.ToString("0.###") + "(" + kv.Value.Note + ")")) + "]");
            }
            c.Damage = dmg; c.Energy = en; c.Support = sup;
        }

        // shields on recipients
        foreach (var g in effects.Where(x => x.Value.Kind == KitEffectKind.Shield).GroupBy(x => x.Value.Target))
        {
            Char tc; if (!chars.TryGetValue(g.Key, out tc)) continue;
            double sh = F(tc.E, "Shield", 0), ds = sh - tc.ShieldStat, grant = g.Sum(x => x.Value.Amount);
            string sk = g.Select(x => x.Key).Distinct().Count() == 1 ? g.First().Key : "(mixed)";
            double incoming = chars.Values.Where(x => x.Team != tc.Team && !double.IsNaN(x.DmgStat)).Sum(x => Math.Max(0, F(x.E, "Damage", x.DmgStat) - x.DmgStat));
            bool exact = Math.Abs(ds - grant) < Quant || Math.Abs(sh - grant) < Quant;
            if (incoming < 0.001) Check(sk, "shield", exact, "t" + t.Number + " dShield " + ds.ToString("0.##") + " shield " + sh + " predicted +" + grant);
            else Check(sk, "shield(under enemy damage)", exact || (ds < grant + Quant && grant - ds <= incoming + Quant), "t" + t.Number + " dShield " + ds.ToString("0.##") + " predicted +" + grant + " enemy damage " + incoming.ToString("0.##"));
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
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition"); Char tk;
                if (tp.HasValue && chars.TryGetValue(ef.Target, out tk))
                {
                    var p0 = CurrentPos(tk);
                    double err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount);
                    var spec = SpecFor(live, ef); var inp = Vec(tk.E, "InputDirection") ?? default(Vector2); float ms = (float)F(tk.E, "MovementSpeed", 0);
                    if (spec != null && V2.Len(inp) > 0.5f && KnockbackRules.UseInputInfluence) { var u = V2.Norm(inp); float k = spec.InputOffset(ms, ef.Amount, ef.Duration); err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount + u * k); }
                    Measure(kv.Key + " " + bname + " TargetPosition error with input influence (m)", err);
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " " + bname + " err " + err.ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || CastObjects.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn);
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // spawns: predicted Spawn (type, count) vs recorded owned spawns of that type this tick
        var predSpawn = effects.Where(x => x.Value.Kind == KitEffectKind.Spawn).GroupBy(x => x.Value.TypeId).ToList();
        foreach (var g in predSpawn)
        {
            int rec = spawnedOwned.Count(e => e.TypeId == g.Key && g.Any(x => owned[Id(e)] == x.Value.Source));
            string sk = g.Select(x => x.Key).Distinct().Count() == 1 ? g.First().Key : "(mixed)";
            Check(sk, "spawn:" + Name(cat, g.Key), rec == g.Count(), "t" + t.Number + " predicted " + g.Count() + " " + Name(cat, g.Key) + (g.First().Value.Note == "wave" ? " (stacks " + g.First().Value.Amount + ")" : "") + " recorded " + rec);
        }
        foreach (var grp in spawnedOwned.Where(e => SpawnObjects.Contains(e.TypeName)).GroupBy(e => e.TypeId))
        {
            bool pred = predSpawn.Any(g => g.Key == grp.Key);
            Check("recall:" + grp.First().TypeName, "explained", pred, "t" + t.Number + " recorded " + grp.Count() + " " + grp.First().TypeName + " spawns not predicted");
        }
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ReduceCooldown)) T.Add("(cooldown, not on the wire)|" + kv.Key + " " + kv.Value.Note, true);
    }

    static string CharType(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName + "/t" + c.Team + (c.Dead ? "/dead" : "") + (c.UnHitable ? "/unhitable" : "") : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"HammerOfJustice","Strikes","script","melee hit list (Strikes, Angle 90 / Radius 1.9, one target); Damage 10 + EnergyGain 6; EnchantedWeapon +3 while Lightbringer; x1.25 under AegisOfValorBuff","HammerOfJustice"},
        new[]{"HammerOfJusticeSecond","Strikes","script","same script (chain link 2, inherits Damage 10 / EnergyGain 6)","HammerOfJusticeSecond"},
        new[]{"HammerOfJusticeCharged","Strikes","script","JusticeCharge (Rage=1, RageTickTime 8 s; Cast/Vitals) swap; AreaMelee 140/2.4 hit list; primary (nearest) Damage 20 + Stun 0.5, others AreaDamage 12; EnergyGain 5; EnchantedWeapon +3 / +0.2 s stun while Lightbringer","HammerOfJusticeCharged"},
        new[]{"HolyLight","Strikes","script","throw landing (TimeUntilHit 0.25); ONE recipient: nearest ally/self to TargetPosition inside Radius 1.4 + body; Healing 14 x(1 + 0.15 per Lightbringer carrier); EnergyGain floor(6 x healed / 14); charges + HolyLightCooldownBooster 0.5 s/hit = Cast","HolyLight"},
        new[]{"Intervene","Movement","script","Dash = Movement (UseMinRange clamp [4, 6], Duration*D/Range, ForcedStop); ally contact (HitPlayer without HitEnemy) / dash end within DashEndRadius 2.4: Lightbringer 5.5 s + Healing 9 on Ulric and ally, EnergyGain 5 x ally healed/9; enemy: Damage 12 (+3 Penitence), EnergyGain 5, Knockback 0.6/0.1 along the dash, Penitence 3 s","Intervene"},
        new[]{"InterveneExtended","Movement","script","Initiation rite variant (Range 8.4, Duration 0.45); Intervene script (no v410 evidence)","InterveneExtended"},
        new[]{"Crusade","Movement","script","EX Intervene dash; enemies (Targets list) Damage 12 + GradualSlow 1.5 s; allies Healing 9 + Lightbringer 4 s on both (1 v410 cast)","Crusade"},
        new[]{"DivineShieldBuff","Effects","script","DirectionalShield 150 deg, 1.5 s; blocks = ShieldStacks (host); removal: DivineShieldProjectile waves 1 / 3 (stacks >= 2) / 5 (>= 3); LightsEmbrace heal 12/6/3 per stack","DivineShieldBuff"},
        new[]{"DivineShieldProjectile","Projectile","script","piercing flight = Projectile; per enemy: Damage 12 (+6 vs live RadiantHitBuff), EnergyGain 4, Knockback 0.6/0.1, BlindingLightBlind 2 s, RadiantHitBuff 0.5 s","DivineShieldProjectile"},
        new[]{"Sanctuary","Strikes","script","EX Divine Shield PBAoE (impact spawn+1) allies Radius 4: Healing 18 + SanctuaryShield 18 for 2.5 s (1 v410 cast)","Sanctuary"},
        new[]{"SmiteBuff","Effects","script","Charges 3 / Duration 5 (slot -> SmiteProjectileAbility chain = Cast); Halo: HaloShieldBuff + 12 shield on Ulric","SmiteBuff"},
        new[]{"SmiteProjectile","Projectile","script","flight = Projectile (Speed 22, Range 8.5); Damage 14 + EnergyGain 7","SmiteProjectile|"},
        new[]{"SmiteProjectileSecond","Projectile","script","same script; Damage 18","SmiteProjectileSecond"},
        new[]{"SmiteProjectileThird","Projectile","script","same script; Damage 22; HolyFire (TriggerSpell): target +BonusDamage 6 (28), other enemy characters AreaDamage 16 within Radius 2.6","SmiteProjectileThird"},
        new[]{"LawBringerLeap","Movement","script","TravelBuff hop in place (Movement MaxRange 0, Duration 0.7); age >= 0.7 s (no look-ahead): spawns AreaSpell LawBringerProjectile along the aim","LawBringerLeap"},
        new[]{"LawBringerProjectile","Projectile","script","PositionCurve flight = Projectile (Range 6); enemy hit: Damage 10 + LawBringerInAir StunDuration 1.8; Vindicator Intervene cooldown (unverified)","LawBringerProjectile"},
        new[]{"AegisOfValor","Projectile","script","CurveProjectile (guide = owner); enemy hit (host: enemy at the in-air spawn): damage 28 + 16 x RangeCurve(age/0.7) x 10/11, Incapacitate 2.2 s, AegisOfValorInAirSpell spawned at the hit","AegisOfValor|"},
        new[]{"AegisOfValorBuff","Effects","script","pickup buff: Shield 24 for 5 s; owner damage x1.25 (DamageFactor, applied by UlricData.Dmg); HasteFactor 0.25 = Effects fold","AegisOfValorBuff"},
        new[]{"AegisOfValorInAirSpell","Strikes","exception","throw of the returning shield (Strikes T7 removal rule; owner is not a champion pose); spawn scored on the AegisOfValor row","recall:AegisOfValorInAirSpell"},
        new[]{"Lightbringer","Effects","exception","favor buff (HealingIncrease 0.15 on this Ulric's heals; read by UlricData.Heal; EnchantedWeapon condition); applied by Intervene/Crusade","recall:Lightbringer"},
        new[]{"Penitence","Effects","exception","Penitence rite debuff (HealingReduction 0.25 = Effects healing fold); applied by Intervene","recall:Penitence"},
        new[]{"HaloShieldBuff","Effects","exception","shield carrier (Halo / DivineProtectionNew); amount comes with the applier's Shield effect","recall:HaloShieldBuff"},
        new[]{"RadiantHitBuff","Effects","exception","marker 0.5 s: read by DivineShieldProjectile (+BonusDamage 6)","recall:RadiantHitBuff"},
        new[]{"BlindingLightBlind","Effects","generic","BlindDebuff (vision reduction = Effects/BlindDebuff template); applied by DivineShieldProjectile","recall:BlindingLightBlind"},
        new[]{"LawBringerInAir","Effects","generic","InAirBuff (airborne stun, Height 2.3) template; applied by LawBringerProjectile","recall:LawBringerInAir"},
        new[]{"SanctuaryShield","Effects","exception","shield carrier 18 for 2.5 s; amount comes with the Sanctuary Shield effect","recall:SanctuaryShield"},
        new[]{"RadiantShieldBuff","Effects","exception","RadiantShield rite haste stacks (HasteFactors 0.25/0.45/0.6, MaxStacks 3); applied per block by DivineShieldScript; no v410 evidence","RadiantShieldBuff"},
        new[]{"AegisOfValorArea","(none)","exception","BaseObject: shield lands without a target (Duration 0.5) then spawns AegisOfValorReturn; no gameplay effect observed (2 v410)","AegisOfValorArea"},
        new[]{"AegisOfValorReturn","(none)","exception","BaseObject: returning shield flight (Speed 22) to the owner; consumed = AegisOfValorBuff pickup (2 v410)","AegisOfValorReturn"},
        new[]{"AegisOfValorPickUp","(none)","exception","PickUp (Duration 7, PickUpRange 0.5): grants AegisOfValorBuff (scripted) - never spawned as its own entity in v410","AegisOfValorPickUp"},
        new[]{"AegisOfValorReflected","Projectile","exception","reflected Aegis (ParentType AegisOfValor, Speed 22, Range 11): no v410 evidence","AegisOfValorReflected"},
        new[]{"DivineShieldFireHelper","(none)","exception","spawner of the waves (CastObject DivineShieldProjectile, Angle 6 spread): folded into DivineShieldScript.OnRemoved (Spawn effects)","DivineShieldFireHelper"},
        new[]{"SmiteCancel","(none)","generic","removes SmiteBuff (BuffType) on the cancel ability: Effects RemoveBuff by type","SmiteCancel"},
        new[]{"JusticeCharge","Cast","generic, gated","ChargedAbility/RageTicker (Cast/Vitals R1/R3: 41/42 recharges exactly 8 s); Intervene ally favor also refills Rage (observed here, needs a host hook)","(vitals)"},
        new[]{"HolyLightCooldownBooster","Cast","generic","CooldownBooster 0.5 s per hit (Cast spec R9, CooldownBoosterSpec)","HolyLightCooldownBooster"},
    };
    static readonly string[][] RiteTable = {
        new[]{"EnchantedWeaponUpgrade","script, gated","Hammer +BonusDamage 3 and charged stun +0.2 s while Ulric carries Lightbringer","equipped (261124-060238)"},
        new[]{"PenitenceUpgrade","script, gated","Intervene enemy hit +BonusDamage 3 and Penitence debuff BuffDuration 3 (13/13)","equipped"},
        new[]{"LightsEmbraceUpgrade","script, partial","DivineShield: blocks heal allies within Radius 3 by 12/6/3 (Healing list); sequence restart rule open (DivineShieldBuff heal rows)","equipped"},
        new[]{"HaloUpgrade","script, gated","Smite cast: HaloShieldBuff + ShieldAmount 12 on Ulric for 3 s (27/27 buff, 27/27 shield)","equipped"},
        new[]{"HolyFireUpgrade","script, gated","SmiteProjectileThird hit: target +BonusDamage 6, other enemy characters AreaDamage 16 within Radius 2.6","equipped"},
        new[]{"CleaveUpgrade","script","HammerOfJusticeCharged +BonusDamage 2 (UpgradeType 6)","no v410 evidence"},
        new[]{"DevotionUpgrade","script","HolyLight +HealingBonus 3 on Lightbringer targets","no v410 evidence"},
        new[]{"FaithUpgrade","exception","HolyLight recharge bonus (HealingRechargeBonus 1): Cast charges, not a kit script","no v410 evidence"},
        new[]{"InitiationUpgrade","generic","ability swap Intervene -> InterveneExtended (Rites engine AbilityExtended/AbilitySlot 2)","no v410 evidence"},
        new[]{"RadiantShieldUpgrade","script","DivineShield block: RadiantShieldBuff stack (haste 0.25/0.45/0.6)","no v410 evidence"},
        new[]{"HolyShacklesUpgrade","script","Smite projectile hit: Slow (37) SlowFactors[ProjectileNumber] 0.35/0.4/0.45 for 1.2 s","no v410 evidence"},
        new[]{"VindicatorUpgrade","script","LawBringerProjectile hit: Intervene cooldown -4 s (ReduceCooldown); LawBringer cooldown -3 s (CooldownReduction, Rites engine)","no v410 evidence"},
        new[]{"AegisOfPowerUpgrade","exception","AegisOfValorBuff x Factor 2 (DamageFactor/HasteFactor/Shield?): rule unknown","no v410 evidence"},
        new[]{"DivineProtectionNewUpgrade","script","Intervene favor: HaloShieldBuff + ShieldAmount 12 for ShieldDuration 1.5","no v410 evidence"},
        new[]{"DivineAbundanceUpgrade","script","HolyLight on a Lightbringer ally heals Ulric SelfHealing 9","no v410 evidence"},
        new[]{"DivineProtectionUpgrade","generic","Lightbringer DamageReduction 0.1 (Effects fold)","no v410 evidence"},
        new[]{"RighteousnessUpgrade","exception","DivineShield/Sanctuary variant (no own constants; same-name overrides in the Rites engine)","no v410 evidence"},
    };

    static readonly List<string> Findings = new List<string> {
        "Ulric's retail folder is Characters\\Paladin: champion type Paladin 1455985392 = the ledger champion id. v410 Paladins: 261124-060238 (PRIVATE, 5 entities 20:1, 219:2, 806:2, 716:3, 651:4; rites EnchantedWeapon, Penitence, LightsEmbrace, Halo, HolyFire) and 261126-032744 (TRAINING, 22:1, no loadout). 419 attributed releases (362 + 57): HolyLight 78, HammerOfJustice 66, HammerOfJusticeCharged 41, HammerOfJusticeSecond 41, Intervene 40, SmiteProjectile 29, SmiteBuff 29, DivineShieldBuff 27, SmiteProjectileSecond 26, SmiteProjectileThird 22, AegisOfValor 9, LawBringerLeap 9, Crusade 1, Sanctuary 1; every one is driven by a script in this gate.",
        "The kit is not the old host's naming: Q/E are DivineShield (DirectionalShield + DivineShieldProjectile waves, the old 'Radiant Shield/Waves') and Smite (SmiteBuff Charges 3 -> SmiteProjectile x3); R = LawBringer, F = AegisOfValor; EX = Crusade (Intervene), Sanctuary (DivineShield), HammerOfJusticeCharged is the JusticeCharge (Rage) swap. There is no Seismic Shock in Characters\\Paladin.",
        "AegisOfValorBuff (pickup of the returned shield) multiplies all of Ulric's damage by 1 + DamageFactor 0.25 (Hammer 12.5, charged 25, Intervene 18.75, Smite 22.5); buffs ending this tick by Duration no longer count (Smite 18 on the Aegis expiry tick).",
        "Holy Light heals exactly one recipient: the ally (self included) nearest TargetPosition by centre distance inside Radius 1.4 + body, pre-move poses (78/78 landings raise at most one Health; self is healed even when the ally is closer by edge). Energy = floor(EnergyGain 6 x effective heal / Healing 14) (12 -> 5, 4 -> 1, 0 on a full target).",
        "Lightbringer: Ulric's heals are x(1 + 0.15 per carrier of his Lightbringer among {Ulric, recipient}) additively (16.1 one carrier, 18.2 = 14 x 1.3 both). Open split: a self-heal with Lightbringer raises his Health by 16.1 while Support and energy credit 18.2.",
        "Intervene: HitPlayer is set on any champion contact (enemy impacts set HitPlayer and HitEnemy together), so ally contact = HitPlayer without HitEnemy. Ally favor: Lightbringer 5.5 s + Healing 9 on Ulric and the ally (both credit Support), EnergyGain 5 scaled by the ally's effective heal (0 on a full ally). Enemy: Damage 12 + Penitence 3, EnergyGain 5, Knockback 0.6/0.1 along the dash, Penitence 3 s. Movement handles the [4, 6] min-range clamp and Duration*D/Range. No v410 favor at dash end without contact was needed (all 17 Lightbringer spawns are explained by contacts).",
        "Hammer of Justice: EnchantedWeapon adds +3 damage and +0.2 s charged stun only while Ulric carries Lightbringer (stuns 0.7 vs 0.5). HammerOfJusticeCharged: the primary (nearest the owner) takes Damage 20 + Stun 0.5, other listed targets AreaDamage 12; EnergyGain 5 once.",
        "Smite: HolyFire makes SmiteProjectileThird deal 22 + BonusDamage 6 = 28 to its target and AreaDamage 16 to other enemy characters within Radius 2.6 (not RiteOfBonesObject). Halo: HaloShieldBuff + 12 shield on Ulric with every SmiteBuff (27/27).",
        "Divine Shield: waves on removal = 1 / ProjectilesLevel2Count 3 (stacks >= 2) / ProjectilesLevel3Count 5 (>= 3) DivineShieldProjectile, none at 0 stacks (16/16 removal ticks). Piercing wave hits come from the synced Targets list (the last one with the removal, LastTargetHit): Damage 12, EnergyGain 4, Knockback 0.6/0.1 (0.008 m median TargetPosition error), Blind 2 s, RadiantHitBuff 0.5 s. LightsEmbrace heals 12/6/3 on successive blocks, but the sequence does not always restart per shield (first block healing 6, or 18 = 12 + 6 on one stack): rule open.",
        "Law Bringer: LawBringerProjectile spawns at leap age >= Duration 0.7 on the world clock (no look-ahead, 9/9); hit: Damage 10 + LawBringerInAir 1.8 s. Sanctuary resolves on spawn+1 (PBAoE rule A7): Healing 18 + SanctuaryShield 18.",
        "Aegis of Valor: the CurveProjectile has no StartPosition/Range on the wire; the hit target is the enemy at the AegisOfValorInAirSpell spawn (0.006 m median). Damage = MinDamage 28 + 16 x clamp(RangeCurve(age / MaxLifeTime) x MaxDamageRange / MaxRange) on the world-clock flight age (4/4 champion hits within 0.1; not the travelled distance, which gives 32.2-38.7 for 33.1-37.1). Incapacitate 2.2 s; AegisOfValorBuff gives Shield 24 (7/7).",
        "Training dummies ArenaInvinciDummy / ArenaRangeDummy never raise the attacker's Damage stat (host rule; counted unscored).",
        "Residuals: Hammer/charged/DivineShield hits listed in TargetsHit that dealt 0 damage and gave no energy (Astronomer 788:2 t11235, 726:3 t17087, 649:4 t22530: immunity state not identified); Intervene knockback TargetPosition error 0.23 m median (5/13 over 0.35 m, the dash direction and the post-ForcedStop pose differ); 2 Smite knockbacks with no predicted cause (t13847, t16820); one DivineShieldProjectile hit seeded a tick late (t13431); 22 '(none predicted)' energy rises are +25 round/orb energy and non-kit gains.",
    };
    static readonly string[] LibraryRequests = {
        "KitApi: KitEffectKind.GainRage (or a Vitals hook) - Intervene ally favor refills Ulric's JusticeCharge Rage (TeamArenaIntervene sets Hammers.ChargedAt); scripts cannot express it today.",
        "KitApi: OnBlocked(ctx, obj, attacker, sourceObject) for DirectionalShield buffs (DivineShield) instead of OnHit with the owner view; the gate seeds blocks from the synced ShieldStacks.",
        "KitApi: dash contact events need the contact kind (ally/enemy) and the host's Displacement.FindContact result; the gate infers contacts from HitPlayer/HitEnemy and the nearest character.",
        "KitApi/Effects: healing modifiers (Lightbringer HealingIncrease on the source's heals, Penitence HealingReduction on the recipient) belong in an Effects healing fold; UlricData.Heal multiplies by hand.",
        "KitApi: recipient vitals for scripts (IKitContext.TryVitals) - HolyLight/Intervene energy is floor(EnergyGain x effective heal / Healing); the kit emits Energy with Note 'ScaleByHealed:index:gen' and the host scales it (same request as Lucie).",
        "Effects: an outgoing-damage modification for AegisOfValorBuff (DamageFactor 0.25, AegisOfPower Factor) instead of UlricData.Dmg; buffs expiring this tick must already be gone when the tick's hits resolve.",
        "Build: the shared bin/DataHost.KitApi.dll did not exist at build time; build_kit_ulric.ps1 references it when present and otherwise compiles Kits/KitApi.cs in.",
        "KitApi: KitBuffView.Stacks and ApplyBuff Amount = stacks (RadiantShieldBuff MaxStacks 3) as already requested by the Freya kit.",
        "Components/ProjectileRules: CurveProjectile (AegisOfValor) has no StartPosition/Range on the wire; the host must expose the hit target and position (this gate infers them from the AegisOfValorInAirSpell spawn).",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(';');
            var keys = T.C.Keys.Where(k => prefixes.Any(p => p.EndsWith("|") ? k.StartsWith(p, StringComparison.Ordinal) : k.StartsWith(p + "|", StringComparison.Ordinal))).ToList();
            GateEvidence.Row(keys);
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = n == 0 ? (row[2] == "script" ? "scripted, no v410 checks" : row[2] + ", no v410 checks") : 100.0 * p2 / n >= 95 ? row[2] == "script" ? "scripted, gated" : row[2] + ", gated" : row[2] == "script" ? "scripted, partial" : row[2] + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(26) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        var listed = new HashSet<string>(KitTable.Select(r => r[0]).Concat(RiteTable.Select(r => r[0])));
        var others = cat.Types.Where(x => x.Path != null && x.Path.StartsWith(UlricData.Folder, StringComparison.Ordinal) && !listed.Contains(x.Name)).OrderBy(x => x.Name)
            .Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "Paladin" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : "unclassified" },
                { "note", x.Is("Ability") ? "ability row: release timing/energy/cooldown/charges by the Cast library (cast gate)" : "" } }).ToList();
        var rites = RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] }, { "evidence", r[3] } }).ToList();
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = UlricKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(UlricKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Ulric kit scripts (dataserver/Kits/Ulric; retail folder Characters\\Paladin, champion type 1455985392) replay-seeded against every v410 recording with a Paladin. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; melee hit lists use the recorded TargetsHit; dash contacts, piercing hits, Aegis hits and shield blocks are host events seeded from the recording." },
            { "summary", new Dictionary<string, object> { { "byVersion", GateEvidence.Summary() }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table }, { "riteTable", rites }, { "otherObjects", others }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes; '(cooldown, not on the wire)' counts cooldown reductions; '(support from absorbed shield)' counts Support rises while an Ulric shield lives without a predicted heal. recall:* rows count recorded Ulric-owned spawns explained by a prediction on the same tick." } };
        Out.WriteLine(GateEvidence.Line());
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        if (outPath != "-")
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
        }
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"] + " max " + ((Dictionary<string, object>)dist[kv.Key])["max"] + " n=" + kv.Value.Count);
        foreach (var kv in Fails.OrderBy(k => k.Key)) { Out.WriteLine("FAIL " + kv.Key + " (" + (T.C[kv.Key][0] - T.C[kv.Key][1]) + "/" + T.C[kv.Key][0] + ")"); foreach (var s in kv.Value.Take(4)) Out.WriteLine("    " + s); }
        foreach (var s in Probe.Take(120)) Out.WriteLine("PROBE " + s);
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
