// BakkoGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...] [--debug]
// Replay-seeded gate for the Bakko kit scripts (Kits/Bakko/BakkoKit.cs) on every v409 recording with a Vanguard (Bakko; retail folder
// Characters\Vanguard). No v410 recording has Bakko; v409 gameplay is identical to v410 (only SharedSeason types differ: outputs/Data host -
// v409 round trip.json), so the replays are decoded with the v409 schema (dataserver/data/v409) and scored against the v410 catalog constants.
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Bakko-owned object a script drives (state
// seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnNegated / OnMoved / OnRemoved like MatchSim would, and compares
// the emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Bakko vs his Damage stat rise
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted Heal (The Red Axe) vs his Health rise (exact without incoming enemy damage, else consistent)
//   rage     : kit Rage ledger vs the recorded Vanguard Rage field on ticks where either changes; RageOnCast vs ledger at Blood Axe spawn
//   buffs    : predicted ApplyBuff (target, type) vs recorded Bakko-owned buff spawns on that target this tick (+ Duration)
//   knockback: predicted Knockback vs recorded spawn (type, Duration exact, TargetPosition distance)
//   consume  : predicted RemoveBuff vs recorded removal of that buff type on the target this tick
//   shield   : predicted Shield grant vs the target's Shield rise (exact without enemy damage, else consistent)
//   recall   : recorded Bakko-owned buff spawns explained by a prediction on the same tick
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded (Blood Axe)
//   contact  : host dash contact predictor (swept body on the dash step) vs the recorded grab tick (Shield Dash / Heroic Charge)
// Hit inputs (the host's component events): projectile hits = recorded removal Target; melee hits = recorded TargetsHit; dash contacts =
// the recorded grab (first Bakko-owned HeroicChargeControlDebuff of that ability; Shield Slam / Bulwark Bash: first Bakko-owned buff of that
// ability on the enemy); Heroic Charge impact = the recorded release of the control debuff; Bulwark negations = enemy melee hit lists that
// name Bakko while his BulwarkBuff lives (OnNegated IsMelee).
// Report: outputs/Data host - Bakko kit gate.json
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
using DataHost.Kits.Bakko;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class BakkoGate
{
    static TextWriter Out;
    /// <summary>Every v409 recording with a Vanguard (RoundTripV409 census): 11 installed + 1 in Old\409\ClientReplays.</summary>
    static readonly string[] V409 = { "240325-064701", "240402-053145", "240724-045057", "240724-050255", "240725-044814", "250728-060024", "250728-063437",
        "250728-064341", "250729-183454", "251029-045443", "251029-050819", "260506-133736" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, DashStopPayload = 390104445;
    const string Champion = "Vanguard";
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
    static readonly SortedDictionary<string, int> Counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
    static void Count(string k) { int n; Counts.TryGetValue(k, out n); Counts[k] = n + 1; }

    // ------------------------------------------------------------ mirrors
    sealed class Char
    {
        public EntityState E; public EntityId Id; public int Team; public float Radius = 0.5f;
        public Vector2 Pos, PrevPos; public bool HasPos, HasPrev; public Vector2? Aim;
        public double Health, Shield, Energy, Damage, DmgStat = double.NaN, ShieldPrev = double.NaN, HpPrev = double.NaN; public bool HaveStats;
        public bool Dead, UnHitable, Dummy;
        public int RecRage = -1, LastMountTick = -1000;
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
        public HashSet<EntityId> MeleeSeen; public bool Grabbed; public int ContactPredTick = -1;
        public Vector2 DashFrom, DashTo; public bool HasDash;
    }

    static int Run(string[] args, string root)
    {
        var replays = V409;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        Debug = args.Contains("--debug");
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 ? pos[1] : Path.Combine(repo, "outputs", "Data host - Bakko kit gate.json");   // "-" = no report file

        // v409 schema (decode) + v410 catalog constants (gameplay identical)
        string data409 = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
        if (!File.Exists(Path.Combine(data409, "NetworkStructure.bin"))) data409 = Path.Combine(root, @"Old\409");
        var schema = NetworkSchema.LoadClient(data409, new NetworkSchemaOptions { GameplayVersion = 409 });
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        BakkoKit.Install(cat);
        var D = BakkoKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(BakkoData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var replayInfo = new List<object>();
        var dirs = new[] { RetailPaths.Replays, Path.Combine(root, @"Old\409\ClientReplays") };

        foreach (var rn in replays)
        {
            string file = null;
            foreach (var dir in dirs) { if (!Directory.Exists(dir)) continue; file = Directory.GetFiles(dir, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn)); if (file != null) break; }
            if (file == null) { Out.WriteLine("missing " + rn); continue; }
            var hdr = ReplayReader.ReadHeader(file); Rec = rn;
            if (hdr.GameplayVersion != 409) { Out.WriteLine(rn + ": GameplayVersion " + hdr.GameplayVersion + ", skipped"); continue; }
            MapGeometry map = null;
            try { map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12"); map.SetCollision(MapGeometry.SpawnBlock, false); } catch (Exception ex) { Out.WriteLine(rn + ": map " + hdr.Map + " not loaded (" + ex.GetBaseException().Message + ")"); }
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, schema).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            DamageSynced.Clear();
            foreach (var t in new ReplayWorld(file, schema).Ticks())
                foreach (var e in t.Updated) if (e.TypeName == Champion && F(e, "Damage", 0) > 0) DamageSynced.Add(Id(e));
            var w = new ReplayWorld(file, schema);
            var chars = new Dictionary<EntityId, Char>(); var bakko = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();   // object -> Bakko champion
            var anyOwner = new Dictionary<EntityId, EntityId>(); // any object -> its champion
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
            D.Rage.Clear();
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
                        if (e.TypeName == Champion) bakko.Add(c.Id);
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
                if (bakko.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !bakko.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { if (it == null) continue; var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                foreach (var f in bakko) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue) ctx.Aim[f] = fc.Aim.Value; }
                // round start: MountBuff on a Vanguard resets the Rage ledger (recorded Rage drops to 0 a few ticks later)
                foreach (var e in t.Spawned)
                    if (e.TypeName == "MountBuff") { var tg = Ref(e, "Target"); Char bc; if (tg.HasValue && bakko.Contains(tg.Value)) { D.Rage[tg.Value] = 0; if (chars.TryGetValue(tg.Value, out bc)) bc.LastMountTick = t.Number; } }
                // releases (AbilityCastCount steps attributed to CastingAbilityType)
                foreach (var b in bakko)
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
                    if (bakko.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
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
                        if (tp.HasValue) { l.DashFrom = oc.Pos; l.DashTo = tp.Value; l.HasDash = true; var dv = tp.Value - oc.Pos; if (V2.Len(dv) > 1e-3f && !ko.State.Has("Direction")) ko.State["Direction"] = V2.Norm(dv); }
                    }
                    if (type.Name == "BloodAxe")
                    {
                        int rec = ko.State.Has("RageOnCast") ? ko.State.Int("RageOnCast", 0) : 0, led = D.RageOf(champ);
                        Check("BloodAxe", "rageOnCast(ledger)", rec == led, "t" + t.Number + " RageOnCast " + rec + " ledger " + led);
                        if (!UseRecordedRageOnCast) ko.State["RageOnCast"] = led;
                    }
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts
                foreach (var l in live.Values.ToList())
                {
                    if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                    if (l.O != null && MeleeDef.IsMelee(l.O.Type) && (t.Spawned.Contains(l.E) || t.Updated.Contains(l.E)))
                    {
                        if (l.MeleeSeen == null) l.MeleeSeen = new HashSet<EntityId>();
                        foreach (var tid in Hits(l.E))
                        {
                            if (!l.MeleeSeen.Add(tid)) continue;
                            var view = ctx.Views.FirstOrDefault(v => v.Id == tid);
                            if (view.Id != tid) continue;
                            if (!t.Spawned.Contains(l.E)) Measure(l.Type + " melee hit after spawn (ticks)", (t.Ms - l.O.SpawnMillis) / 34.0);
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
                        bool grabType = l.S is ShieldDashScript || l.S is HeroicChargeScript;
                        if (grabType && (e.TypeId != D.ControlDebuff.Id || l.Grabbed)) continue;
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
                }
                // Heroic Charge impact = recorded release of its control debuff
                foreach (var kv in removedBy)
                {
                    var e = kv.Key; if (e.TypeId != D.ControlDebuff.Id) continue; EntityId champ; if (!owned.TryGetValue(Id(e), out champ)) continue;
                    int ab = TypeRef(e, "AbilityType");
                    foreach (var l in live.Values.ToList())
                        if (l.O != null && l.S is HeroicChargeScript && l.O.AbilityType == ab && l.O.Owner == champ)
                        {
                            Measure("HeroicCharge control debuff: recorded release - grab (ms)", t.Ms - l.O.Get("grabMs", t.Ms));
                            ctx.Effects.Add(Marker(l)); ((HeroicChargeScript)l.S).Impact(ctx, l.O);
                        }
                }
                BulwarkTriggers(ctx, t, live, anyOwner, chars);
                // 4. post-move: OnMoved, then removals (post-move owner pose)
                ctx.PostMove = true;
                foreach (var l in live.Values.ToList()) if (l.O != null) { ctx.Effects.Add(Marker(l)); l.S.OnMoved(ctx, l.O); }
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
                Compare(ctx, t, bakko, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
            Out.WriteLine(rn + ": Vanguard " + string.Join(",", bakko) + " ticks " + ticks + " scripted objects " + objects + " releases " + releases.Values.Sum());
            foreach (var kv in releases) { int k; TotalReleases.TryGetValue(kv.Key, out k); TotalReleases[kv.Key] = k + kv.Value; }
            if (bakko.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "folder", Path.GetDirectoryName(file) }, { "vanguard", bakko.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "releases", releases }, { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => Name(cat, x)).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }
    static readonly HashSet<EntityId> DamageSynced = new HashSet<EntityId>();
    static readonly SortedDictionary<string, int> TotalReleases = new SortedDictionary<string, int>(StringComparer.Ordinal);

    /// <summary>Host events for live Bulwarks: an enemy melee hit list that names the holder is reported as OnNegated(attacker, IsMelee).</summary>
    static void BulwarkTriggers(Ctx ctx, ReplayTick t, Dictionary<EntityState, Live> live, Dictionary<EntityId, EntityId> anyOwner, Dictionary<EntityId, Char> chars)
    {
        foreach (var l in live.Values.ToList())
        {
            if (l.O == null || !(l.S is BulwarkScript)) continue;
            var holder = l.O.Target.IsNone ? l.O.Owner : l.O.Target;
            foreach (var e in t.Spawned.Concat(t.Updated))
            {
                RetailType rt; if (!ctx.Cat.TryGet(e.TypeId, out rt) || !MeleeDef.IsMelee(rt) || !Hits(e).Contains(holder)) continue;
                EntityId a; if (!anyOwner.TryGetValue(Id(e), out a) || a == l.O.Owner) continue;
                Char ac; if (!chars.TryGetValue(a, out ac) || ac.Team == l.O.Team) continue;
                var view = ctx.Views.FirstOrDefault(v => v.Id == a); if (view.Id != a) continue;
                if (Debug) { Vector2 hp; ctx.TryPosition(holder, out hp); var aim = ctx.AimOf(holder); Out.WriteLine("DBGBW " + Rec + " t" + t.Number + " age " + (t.Ms - l.O.SpawnMillis) + " melee " + e.TypeName + " by " + a + " angle " + (aim.HasValue ? (Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(V2.Norm(view.Position - hp), aim.Value)))) * 180 / Math.PI).ToString("0") : "?") + " dist " + V2.Dist(view.Position, hp).ToString("0.00") + " r " + view.SpellCollisionRadius + " bulwark " + l.O.Id + " newhits " + string.Join(",", Hits(e))); }
                ctx.Effects.Add(Marker(l)); l.S.OnNegated(ctx, l.O, view, new KitHitInfo { Source = a, SourceObject = Id(e), SourceType = e.TypeId, IsMelee = true, At = view.Position });
            }
        }
    }

    static bool UseRecordedRageOnCast = true;
    static float DashRadiusScale = 1f;
    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        if (p[0] == "UseRecordedRageOnCast") { UseRecordedRageOnCast = p.Length < 2 || p[1] == "1"; return; }
        if (p[0] == "DashRadiusScale") { DashRadiusScale = float.Parse(p[1], Inv); return; }
        if (p[0] == "ContactPrevStep") { ContactPrevStep = p.Length < 2 || p[1] == "1"; return; }
        var f = typeof(BakkoKit.Measured).GetField(p[0]);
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
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) { "ValiantLeap", "ExtendedValiantLeap", "WarStomp", "ShieldDash", "ExtendedShieldDash", "ShieldSlam",
        "HeroicCharge", "BulwarkBuff", "BulwarkBash", "RecastBuff", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell", "ArenaInventoryManagerBuff" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> bakko, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, BakkoData D, Dictionary<EntityState, Live> live)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<Char, double> incoming = c => chars.Values.Where(x => x.Team != c.Team && !double.IsNaN(x.DmgStat)).Sum(x => Math.Max(0, F(x.E, "Damage", x.DmgStat) - x.DmgStat));

        foreach (var a in bakko)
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
                Check(dk, "damage", Math.Abs(dd - pd) < StatTol, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount + "->" + kv.Value.Target + "/" + TypeNameOf(chars, kv.Value.Target) + "{" + string.Join(" ", ctx.BuffsOn(kv.Value.Target).Select(b => Name(cat, b.TypeId))) + "}" + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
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
            // rage ledger vs recorded
            int rec = (int)F(c.E, "Rage", -1), led = D.RageOf(a);
            var rc = mine.Where(kv => kv.Value.Kind == KitEffectKind.ChargeProgress && kv.Value.Note == "Rage").Select(kv => kv.Key).Distinct().ToList();
            if (rec >= 0 && c.RecRage >= 0 && (rec != c.RecRage || rc.Count > 0))
            {
                if (rc.Count == 0 && rec < c.RecRage && t.Number - c.LastMountTick < 30) T.Add("(round reset)|Rage(ledger)", true);
                else if (rc.Count == 0) T.Add("(rage change, cast object not sent to the recorder)|Rage(ledger)", true);
                else Check("Rage(ledger)", "rage:" + (rc.Count == 0 ? "(none predicted)" : rc.Count == 1 ? rc[0] : "(mixed)"), rec == led, "t" + t.Number + " recorded Rage " + c.RecRage + "->" + rec + " ledger " + led);
                D.Rage[a] = rec;   // resync so one missed swing (melee entity not sent) does not cascade
            }
            if (rec >= 0) c.RecRage = rec;
            c.Damage = dmg; c.Energy = en; c.Shield = sh; c.Health = hp;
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
                    if (spec != null && V2.Len(inp) > 0.5f && KnockbackRules.UseInputInfluence && ef.Note != "inward") { var u = V2.Norm(inp); float k = spec.InputOffset(ms, ef.Amount, ef.Duration); err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount + u * k); }
                    Measure(kv.Key + " " + bname + " TargetPosition error (m)", err);
                    if (Debug && DbgN++ < 400 && kv.Key.Contains("Charge")) Out.WriteLine("DBGKB t" + t.Number + " " + kv.Key + " P0 " + p0 + " TP " + tp.Value + " pre " + tk.Pos + " dir " + ef.Direction + " amt " + ef.Amount + " dur " + ef.Duration + " predPos " + ef.Position + " ownerPost " + (chars.ContainsKey(ef.Source) ? CurrentPos(chars[ef.Source]).ToString() : "?") + " ownerPre " + (chars.ContainsKey(ef.Source) ? chars[ef.Source].Pos.ToString() : "?") + " leapTP " + LeapTP(live, ef.Cause));
                    Measure(kv.Key + " " + bname + " |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " " + bname + " err " + err.ToString("0.00"));
                }
            }
        }
        if (Debug) foreach (var e in spawnedBuffs) if (e.TypeName == "Stun" && Name(cat, TypeRef(e, "AbilityType")) == "BulwarkAbility") Out.WriteLine("DBGBWSTUN " + Rec + " t" + t.Number + " on " + Ref(e, "Target") + (used.Contains(e) ? " matched" : " unexplained"));
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || CastObjects.Contains(e.TypeName)) continue;
            if (!BakkoAbility(cat, TypeRef(e, "AbilityType"))) { T.Add("(foreign owner chain)|recall " + e.TypeName, true); continue; }
            int ab = TypeRef(e, "AbilityType"); string abn = Name(cat, ab);
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            if (Debug && e.TypeName == "Stun" && abn == "BulwarkAbility") { Out.WriteLine("DBGBWREC " + Rec + " t" + t.Number + " stun on " + Ref(e, "Target") + " removed: " + string.Join(",", removedBy.Keys.Select(x => x.TypeName + (Ref(x, "Owner").HasValue ? "/" + Ref(x, "Owner") : ""))) + " spawned: " + string.Join(",", ctx.Effects.Count > 0 ? new string[0] : new string[0])); }
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn + " dur " + F(e, "Duration", -1));
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            bool rec = removedBy.Keys.Any(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec, "t" + t.Number + " predicted consume of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
        }
        foreach (var kv in removedBy)
        {
            var e = kv.Key; if (e.TypeId != D.AdrenalineRushBuff.Id) continue;
            EntityId champ; if (!owned.TryGetValue(Id(e), out champ)) continue;
            if (kv.Value.Record.Fields.Count != 0) continue;   // Duration / replaced / target died
            bool pred = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveBuff && x.Value.TypeId == e.TypeId && x.Value.Target == Ref(e, "Target"));
            Check("recall:consume " + e.TypeName, "explained", pred, "t" + t.Number + " recorded consumption of " + e.TypeName + " on " + Ref(e, "Target"));
        }
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ReduceCooldown)) T.Add("(cooldown, not on the wire)|" + kv.Key + " " + kv.Value.Note, true);
    }

    /// <summary>Damage / Shield / Health stats arrive at 0.1 precision.</summary>
    const double StatTol = 0.101;
    static double DurTol = 0.006;
    /// <summary>Synced Duration is the value floored to 0.01 (0.398 -> 0.39, 0.649 + 0.25 -> 0.89).</summary>
    static bool DurOk(double rec, double pred) { return Math.Abs(rec - pred) < DurTol || Math.Abs(rec - Math.Floor(pred * 100 + 1e-4) / 100) < 0.002; }
    static bool ContactPrevStep = false; static int DbgN;
    /// <summary>Host counter rule for the replay: DirectHitCounter / Trance templates and named negation buffs seen negating Bakko's hits.</summary>
    static readonly HashSet<string> CounterNames = new HashSet<string>(StringComparer.Ordinal) { "Parry", "DivineShieldBuff", "ArcaneBarrierBuff", "SkyStrikeCounter" };
    static bool IsCounterType(RetailType t) { return CounterNames.Contains(t.Name) || (t.Is("DirectHitCounter") && !t.Is("DirectionalShield")) || t.Is("Trance"); }
    /// <summary>Targets whose damage does not count in the attacker's Damage stat (scored by their Health drop instead).</summary>
    static readonly HashSet<string> NoStatTypes = new HashSet<string>(StringComparer.Ordinal) { "ArenaDummy" };
    static bool BakkoAbility(RetailCatalog cat, int id) { RetailType t; return id != 0 && cat.TryGet(id, out t) && t.Path != null && t.Path.StartsWith(BakkoData.Folder, StringComparison.Ordinal); }
    static string LeapTP(Dictionary<EntityState, Live> live, EntityId cause) { foreach (var l in live.Values) if (l.O != null && l.O.Id == cause) return l.O.State.Has("TargetPosition") ? l.O.State.Vec("TargetPosition").ToString() + " dir " + (l.O.State.Has("Direction") ? l.O.State.Vec("Direction").ToString() : "") : "-"; return "gone"; }
    static string TypeNameOf(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"WarAxe","Strikes","script","melee hit list (Strikes); Damage 9 + EnergyGain 6 per character hit; Rage +1 per swing (cap 3); Blood Axe cooldown -0.6; AdrenalineRushBuff: +8 damage, knockback 0.7/0.15 along AimDirection (KnockbackRules ownerBuff variant), consumed","WarAxe;recall:consume AdrenalineRushBuff"},
        new[]{"WarAxeSecond","Strikes","script","same script (second swing of the combo)","WarAxeSecond"},
        new[]{"BloodAxe","Projectile","script","flight = Projectile; spawn spends all Rage (synced RageOnCast); hit Damage 16 + 4/Rage + EnergyGain 6; TheRedAxe heal 2 + 2/Rage; Hamstring GradualSlow 1.2 s; WarlordsAxe +2 +1/Rage; HowlingAxes cooldown","BloodAxe"},
        new[]{"ValiantLeap","Movement","script","TravelBuff leap (Movement); landing at Duration: Radius 2.65 Damage 22 + EnergyGain 5, Slow 0.3 for 1 s, knockback 0.7/0.2 owner->target; AdrenalineRush owner buff 4 s; Bravery; HeroicLeap Rage","ValiantLeap"},
        new[]{"ExtendedValiantLeap","Movement","script","HeroicLeap rite variant (MaxRange 9.6, Radius 2.42); ValiantLeap script","ExtendedValiantLeap"},
        new[]{"WarStomp","Movement","script","EX leap; landing Radius 2.2: Damage 8 + Incapacitate 2.2 s","WarStomp"},
        new[]{"ShieldDash","Movement","script","Dash (Movement); first contact: Damage 12 (+6 DizzyingDash), EnergyGain 6, HeroicChargeControlDebuff for the remaining dash; dash end: DizzyingDash snare 0.25 / 2.5 s; wall: Stun 0.45; AdrenalineSlam buff","ShieldDash"},
        new[]{"ExtendedShieldDash","Movement","script","RagingRam variant (Range 6); ShieldDash script","ExtendedShieldDash"},
        new[]{"ShieldSlam","Movement","script","EX dash; contact: Damage 12, knockback 6/0.6 along the dash, GradualSlow 2.5 s; wall: Stun","ShieldSlam"},
        new[]{"HeroicCharge","Movement","script","ultimate Dash; first contact: Damage 35 + ControlDebuff (carried); impact (control debuff release): AreaDamage 28 within DamageRadius 2.5 + carried target; Stun (MammothStomp)","HeroicCharge"},
        new[]{"BulwarkBuff","Effects","script","DirectionalShield (frontal damage x0.2, host Effects); enemy melee hit on the holder: attacker Stun 1.5 s once per attacker; HoldTheLine shield 14 to allies within 5","BulwarkBuff"},
        new[]{"BulwarkBash","Movement","script","ShieldBash recast Dash; contact: Damage 6, knockback 1/0.2, Weaken 0.4 for 1.5 s","BulwarkBash"},
        new[]{"WarShout","Strikes","script","PBAoE allies within 4 (IgnoreEnemies): WarShoutShield + 40 shield for 2.5 s on spawn+1; Rampage owner buff","WarShout"},
        new[]{"AdrenalineRushBuff","Effects","exception","owner buff from ValiantLeap (AdrenalineRush) / ShieldDash (AdrenalineSlam); consumed by the WarAxe script","recall:AdrenalineRushBuff"},
        new[]{"WarShoutShield","Effects","exception","shield buff; amount comes with the WarShout script's Shield effect","recall:WarShoutShield"},
        new[]{"HeroicChargeControlDebuff","Effects","exception","carry debuff applied by the ShieldDash / HeroicCharge scripts (Duration = remaining dash time)","recall:HeroicChargeControlDebuff"},
        new[]{"Rage(ledger)","Rites","script","Vanguard Rage component: +1 per War Axe swing that hits (MaxRage 3), spent by Blood Axe (RageOnCast), reset at round start","Rage(ledger)"},
        new[]{"RampageBuff","Effects","exception","Rampage rite: War Shout grants it; ability swap to WarAxeRampage/BloodAxeRampage (cast pipeline); no v409 evidence expected","recall:RampageBuff"},
        new[]{"BraveryBuff","Effects","generic","Bravery rite Fortify buff (Effects fold) from the leap landing","recall:BraveryBuff"},
        new[]{"HoldTheLineShield","Effects","exception","HoldTheLine rite shield (14) to allies on Bulwark cast","recall:HoldTheLineShield"},
    };
    static readonly string[][] RiteTable = {
        new[]{"TheRedAxeUpgrade","script","BloodAxeScript: owner heal BattleLustHealing 2 + BattleLustChargeHealing 2 x RageOnCast on hit"},
        new[]{"HowlingAxesUpgrade","script","BloodAxeScript: ReduceCooldown BloodAxe 1.75 s on hit (not on the wire)"},
        new[]{"HamstringUpgrade","script","BloodAxeScript: GradualSlow (BuffType) 1.2 s on hit"},
        new[]{"WarlordsAxeUpgrade","script","BloodAxeScript: +BonusDamage 2 + BonusDamagePerCharge 1 x Rage"},
        new[]{"AdrenalineRushUpgrade","script","ValiantLeapScript: owner AdrenalineRushBuff 4 s on landing; WarAxeScript consumes it (+8, knockback 0.7/0.15)"},
        new[]{"BraveryUpgrade","script","ValiantLeapScript: BraveryBuff 2.5 s on allies within 3"},
        new[]{"HeroicLeapUpgrade","script","ability swap to ExtendedValiantLeap (Rites engine) + Rage +1 on landing"},
        new[]{"ShieldBashUpgrade","generic","Bulwark recast -> BulwarkBashAbility (RecastBuff, Rites engine); BulwarkBashScript"},
        new[]{"MobileDefenceUpgrade","generic","Bulwark haste 0.45 (Effects fold)"},
        new[]{"DizzyingDashUpgrade","script","ShieldDashScript: +6 damage, snare (Slow 0.25) 2.5 s at the dash end"},
        new[]{"AdrenalineSlamUpgrade","script","ShieldDashScript: owner AdrenalineRushBuff on contact"},
        new[]{"RagingRamUpgrade","generic","ability swap to ExtendedShieldDash + cooldown (cast pipeline)"},
        new[]{"MammothStompUpgrade","script","HeroicChargeScript: Stun MammothStompDuration on impact"},
        new[]{"HoldTheLineUpgrade","script","BulwarkScript: HoldTheLineShield 14 to allies within 5 on cast"},
        new[]{"RampageUpgrade","script","WarShoutScript: owner RampageBuff 4 s (primary/secondary ability swap: cast pipeline)"},
        new[]{"AxeAndShieldUpgrade","script","WarAxeScript: ReduceCooldown Bulwark 0.5 s per swing hit (not on the wire)"},
    };
    static readonly List<string> Findings = new List<string> {
        @"Bakko's retail folder is Characters\Vanguard (champion type Vanguard 1422481252 = roster ledger Bakko). No v410 recording has a Vanguard; the 12 v409 recordings (11 installed + 260506-133736 in Old\409\ClientReplays) hold 43 Vanguard entities and ~3,100 releases. Decoded with dataserver/data/v409; v410 catalog constants (no Vanguard constant differs 409->410).",
        "Rage (Vanguard MaxRage 3): +WarAxe.Rage (1) once per War Axe swing that hits a character, capped at 3; Blood Axe spends all of it on release (synced BloodAxe.RageOnCast = ledger 381/381) and the field drops to 0 on the release tick; a round start (MountBuff) clears it. Rage changes with no sent cast object (194: the recorder never received the melee entity / Blood Axe) are not scored.",
        "Blood Axe: Damage 16 + BonusDamage 4 x RageOnCast (28 at 3 Rage), EnergyGain 6; The Red Axe heals the owner BattleLustHealing 2 + BattleLustChargeHealing 2 x RageOnCast on hit (8 at 3 Rage; capped at MaxRecoveryHealth); Hamstring GradualSlow 1.2 s on hit.",
        "War Axe / War Axe Second: Damage 9 + EnergyGain 6 per character hit; AdrenalineRushBuff on the owner adds BonusDamage 8 (17) and its knockback 0.7 / 0.15 along the owner's AimDirection (KnockbackRules ownerBuff:AdrenalineRushBuff variant, TargetPosition error 0.06 m median) and is consumed by the first hit. Hits on a countering target (Parry, DivineShieldBuff, ArcaneBarrierBuff, SkyStrikeCounter) deal nothing and give no energy or Rage.",
        "Valiant Leap lands when age >= Duration 1.0 s on the world clock (no one-frame look-ahead): enemies within Radius 2.65 + body of the landing point (synced TargetPosition): Damage 22, EnergyGain 5, Slow 0.3 for 1 s, and a 0.2 s knockback that PULLS them toward the landing point by min(KnockbackRange 0.7, distance) with no input influence (TargetPosition error 0.014 m median). AdrenalineRush grants AdrenalineRushBuff 4 s only when the landing hit an enemy. War Stomp: Radius 2.2 Damage 8 + Incapacitate 2.2 s.",
        "Shield Dash / Extended Shield Dash: the first contact grabs (HeroicChargeControlDebuff, Duration = remaining dash time floored to 0.01, e.g. 0.466 -> 0.46) and gives EnergyGain 6 at once; Damage 12 is dealt only when the carry ends against a wall (removal payload 390104445), together with WallSlamDebuffType Stun 0.45 s; Dizzying Dash snare (Slow 0.25, 2.5 s) on the dash end.",
        "Heroic Charge: first contact Damage 35 + control debuff for remaining charge time + ImpactDelay 0.25 (0.649 + 0.25 -> 0.89); impact on the control debuff release: AreaDamage 28 to the carried target and enemies within DamageRadius 2.5 of Bakko; Mammoth Stomp stuns all of them 1 s; the non-carried ones are knocked back (recorded |TP-P0| 1.71 m vs KnockbackRange 1.2: distance rule open, n=8).",
        "War Shout: allies whose body is within Radius 4 of the cast Position get WarShoutShield 2.5 s + 40 shield on the tick after the cast object spawns (a new shield replaces the live one: Shield = 40).",
        "Bulwark: an enemy melee hit list that names Bakko while BulwarkBuff lives stuns the attacker 1.5 s (once per attacker) when the attacker is in front (Angle 180) and within Radius 1.25 + body + 0.7; 13 of 26 recorded Bulwark stuns are reproduced: the rest come from non-melee direct hits (DragonPalm dash, RetributionChannel, Riposte, BladeStrikeCharged) that the gate has no host event for.",
        "Synced Duration is floored to 0.01. Damage dealt to ArenaDummy does not count in Bakko's Damage stat (scored by the dummy's Health drop); damage to pets/clones (Queen, ThePrestige) does. Some incoming-damage modifiers on targets (MirrorMage 17 -> 19.6, Psychopomp 22 -> 25) are Effects-level and left as residuals. In 240325-064701 every energy gain is +1 (7 per War Axe hit): an energy modifier outside the kit.",
        "Measured switches (kit-table rate with the alternative; defaults 95.87): LeapLookAhead=1 80.94, LeapPullsInward=0 93.81, AdrenalineRushNeedsHit=0 94.22, ShieldDashDamageOnlyOnWall=0 94.40, RespectCounters=0 95.11, ChargeCarryIncludesImpactDelay=0 95.50; RagePerSwing and LeapCentreTargetPosition do not change the score on this evidence (95.87).",
        "Dash contact predictor (host side, swept owner step this tick vs Radius + body) agrees with the recorded grab tick on 77/216 grabs; the kit is driven by the recorded grab (host event), as Freya's melee lists are driven by TargetsHit.",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Host/MatchSim: report direct hits on a DirectionalShield holder from every source (melee lists, dashes, channels such as RetributionChannel/Riposte, charged melee) through OnNegated with IsMelee/IsProjectile and the attacker; Bulwark stuns on non-melee direct hits are half of the recorded counters.",
        "Host/MatchSim: a 'carry released' event (control debuff end, wall stop) for grab dashes (ShieldDash, HeroicCharge): the gate calls HeroicChargeScript.Impact on the recorded release; MatchSim needs the same hook (or the Displacement library could expose the carried target and its release).",
        "Movement/Displacement: dash removal payload 390104445 = dash stopped by a wall/obstacle (ShieldDash family); hosts should pass KitRemoveReason.Wall for it. FindContact for grab dashes: GrabRange (0.5) vs Radius/FakeRadius is unresolved (77/216 tick-exact).",
        "Cast/Rites: champion resource Rage (Vanguard, Swordmaster) should be a host field set from ChargeProgress Note 'Rage' and copied into BloodAxe.RageOnCast at release; the kit keeps its own ledger until then. Round start must clear it.",
        "Effects: incoming-damage modifiers on targets (MirrorMage ThePrestige, Psychopomp) and the energy modifier seen in 240325-064701 (+1 per gain) are outside the kit; DirectionalShield DamageFactor 0.2 on Bakko's incoming damage is a host fold.",
        "KitApi (additive): IKitWorld.IsCountering is the right hook; hosts should implement it (Parry, DivineShieldBuff, ArcaneBarrierBuff, SkyStrikeCounter negated Bakko's hits in v409).",
        "Movement/KnockbackRules: Valiant Leap is an inward pull to the landing point (min(range, gap), no input influence) - KnockbackRules.For(ValiantLeap) returns an outward push; a 'PullToCentre' PushFrom for TravelBuff landings would remove the kit-side rule.",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat)
    {
        var table = new List<object>();
        int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(';');
            var keys = T.C.Keys.Where(k => prefixes.Any(p => p.Contains("|") ? k == p : k.StartsWith(p + "|", StringComparison.Ordinal))).ToList();
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            string status = n == 0 ? (row[2] == "script" ? "scripted, no v409 checks" : row[2] + ", no v409 checks") : 100.0 * p2 / n >= 95 ? row[2] == "script" ? "scripted, gated" : row[2] + ", gated" : row[2] == "script" ? "scripted, partial" : row[2] + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(26) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        var listed = new HashSet<string>(KitTable.Select(r => r[0]).Concat(RiteTable.Select(r => r[0])));
        var others = cat.Types.Where(x => x.Path != null && x.Path.StartsWith(BakkoData.Folder, StringComparison.Ordinal) && !listed.Contains(x.Name)).OrderBy(x => x.Name)
            .Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "Vanguard" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : "unclassified" },
                { "note", x.Is("Ability") ? "ability row: release timing/energy/cooldown by the Cast library (cast gate)" : "" } }).ToList();
        var rites = RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] } }).ToList();
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = BakkoKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(BakkoKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Bakko kit scripts (dataserver/Kits/Bakko; retail folder Characters\\Vanguard) replay-seeded against every v409 recording with a Vanguard (no v410 recording has Bakko; v409 gameplay = v410). Decoded with the v409 schema (dataserver/data/v409), scored against v410 catalog constants. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; melee hit lists use the recorded TargetsHit; dash grabs use the recorded control debuff spawn." },
            { "summary", new Dictionary<string, object> { { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "releases", TotalReleases }, { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table }, { "riteTable", rites }, { "otherObjects", others }, { "checks", T.Json() }, { "distributions", dist },
            { "removalPayloads", Counts }, { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes; '(cooldown, not on the wire)' counts cooldown reductions (cooldowns are not synced); '(round reset)' counts recorded Rage drops after a MountBuff. recall:* rows count recorded Bakko-owned spawns / consumptions explained by a prediction on the same tick." } };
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
