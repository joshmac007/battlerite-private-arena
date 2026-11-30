// RookGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...] [--debug] [--discover]
// Replay-seeded gate for the Rook kit scripts (Kits/Rook/RookKit.cs) on every v409 recording with a Glutton (Rook; retail folder
// Characters\Glutton, champion type 1318732017 = ledger id). No v410 recording has Rook; v409 gameplay is identical to v410 (only SharedSeason
// types differ: outputs/Data host - v409 round trip.json), so the replays are decoded with the v409 schema (dataserver/data/v409) and scored
// against the v410 catalog constants. The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every
// Rook-owned object a script drives (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnNegated / OnMoved /
// OnRemoved like MatchSim would, and compares the emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Rook vs his Damage stat rise (Health+Shield drop of the target when the stat is not synced)
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted Heal (Eat) vs his Health rise (exact without incoming enemy damage, else consistent)
//   buffs    : predicted ApplyBuff (target, type) vs recorded Rook-owned buff spawns on that target this tick (+ Duration)
//   knockback: predicted Knockback vs recorded spawn (type, Duration exact, TargetPosition distance incl. input influence)
//   recall   : recorded Rook-owned buff spawns explained by a prediction on the same tick
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded (Meat Bolt, Tremor shockwave)
//   contact  : host dash contact predictor (swept reach Radius + ForwardRange on the dash step) vs the first recorded Rush hit tick
// Hit inputs (the host's component events): projectile hits = recorded removal Target, piercing hits = Projectile.PierceHits; melee hits =
// recorded TargetsHit; dash contacts = the first Rook-owned buff of that ability on an enemy; Berserk trigger = a payload-less BerserkTrance
// removal before its Duration (the recorded counter trigger; the hit itself is found in the recording for 25/63).
// Report: outputs/Data host - Rook kit gate.json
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
using DataHost.Kits.Rook;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class RookGate
{
    static TextWriter Out;
    /// <summary>Every v409 recording with a Glutton (RookGate --discover): 6 installed + 2 in Old409ClientReplays.</summary>
    static readonly string[] V409 = { "240325-062249", "240402-044801", "240724-043212", "240724-044201", "250728-061428", "250729-184312", "260506-130018", "260506-133736" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, DashStopPayload = 390104445;
    const string Champion = "Glutton";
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
        public int RecRage = -1, LastMountTick = -1000; public double MoveSpeed = double.NaN;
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
        public HashSet<EntityId> MeleeSeen; public bool Grabbed; public int ContactPredTick = -1; public int PierceSeen;
        public Vector2 DashFrom, DashTo; public bool HasDash;
    }

    static int Run(string[] args, string root)
    {
        var replays = V409;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        Debug = args.Contains("--debug"); if (Debug) RookKit.Log = s => Out.WriteLine("LOG " + Rec + " " + s);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Rook kit gate.json");

        // v409 schema (decode) + v410 catalog constants (gameplay identical)
        string data409 = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
        if (!File.Exists(Path.Combine(data409, "NetworkStructure.bin"))) data409 = Path.Combine(root, @"Old\409");
        var schema = NetworkSchema.LoadClient(data409, new NetworkSchemaOptions { GameplayVersion = 409 });
        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        RookKit.Install(cat);
        RookKit.ApplyOwnModifiers = true;   // the gate runs scripts without the host, so the kit applies its own damage/heal multipliers
        var D = RookKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(RookData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var replayInfo = new List<object>();
        var dirs = new[] { RetailPaths.Replays, Path.Combine(root, @"Old\409\ClientReplays") };
        if (args.Contains("--discover"))
        {
            // every v409 recording whose first 2,000 ticks spawn a Glutton
            foreach (var dir in dirs)
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.GetFiles(dir, "*.clientreplay").OrderBy(x => x))
                {
                    try
                    {
                        if (ReplayReader.ReadHeader(file).GameplayVersion != 409) continue;
                        bool found = false; int n = 0;
                        foreach (var t in new ReplayWorld(file, schema).Ticks()) { if (t.Spawned.Any(e => e.TypeName == Champion)) { found = true; break; } if (++n > 2000) break; }
                        if (found) Out.WriteLine("GLUTTON " + Path.GetFileName(file) + " in " + dir);
                    }
                    catch (Exception ex) { Out.WriteLine("error " + Path.GetFileName(file) + " " + ex.GetBaseException().Message); }
                }
            }
            return 0;
        }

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
            var chars = new Dictionary<EntityId, Char>(); var rook = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();   // object -> Rook champion
            var anyOwner = new Dictionary<EntityId, EntityId>(); // any object -> its champion
            var live = new Dictionary<EntityState, Live>();
            var ctx = new Ctx { Cat = cat, Map = map, Chars = chars, Rites = rites, Buffs = buffs };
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
                        if (e.TypeName == Champion) rook.Add(c.Id);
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
                if (rook.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !rook.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { if (it == null) continue; var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                foreach (var f in rook) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue) ctx.Aim[f] = fc.Aim.Value; }
                // round start: MountBuff on a Glutton resets the Rage ledger (recorded Rage drops to 0 a few ticks later)
                foreach (var e in t.Spawned)
                    if (e.TypeName == "MountBuff") { var tg = Ref(e, "Target"); Char bc; if (tg.HasValue && rook.Contains(tg.Value)) { if (chars.TryGetValue(tg.Value, out bc)) bc.LastMountTick = t.Number; } }
                // releases (AbilityCastCount steps attributed to CastingAbilityType)
                foreach (var b in rook)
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
                    if (rook.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (kitTypes.Contains(e.TypeId)) Count("fields " + e.TypeName + " [" + string.Join(",", e.Schema.Fields.Where((x, i) => e.Seen[i]).Select(x => x.Name)) + "]");
                    Count("spawn " + e.TypeName + " ability " + Name(cat, TypeRef(e, "AbilityType")) + (Ref(e, "Target") == champ ? " on self" : Ref(e, "Target") != null ? " on other" : ""));
                    if (e.Has("Target") && Ref(e, "Target") != null) spawnedBuffs.Add(e);
                }
                var removedBy = new Dictionary<EntityState, RemovedEntity>();
                foreach (var r in t.Removed) if (r.Final != null) removedBy[r.Final] = r;

                foreach (var e in t.Updated) { Live lu; if (live.TryGetValue(e, out lu) && lu.O != null) for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(lu.O.State, e.Schema.Fields[i].Name, e); }
                ctx.Effects.Clear(); ctx.PostMove = false;
                // diagnostics: age of the live cast object of the same ability when its recorded effect buff spawns
                foreach (var e in spawnedBuffs)
                {
                    int ab = TypeRef(e, "AbilityType"); if (ab == 0) continue;
                    foreach (var l in live.Values)
                        if (l.O != null && l.O.AbilityType == ab && l.E != e && owned.ContainsKey(Id(e)) && owned[Id(e)] == l.Owner)
                        {
                            RemovedEntity rr; string end = removedBy.TryGetValue(l.E, out rr) ? " (removal tick " + string.Join("/", rr.Record.Fields.Select(x => x.Name ?? x.Hash.ToString())) + ")" : "";
                            Measure(l.Type + " -> " + e.TypeName + (Ref(e, "Target") == l.Owner ? " (self)" : "") + " recorded at age (ms)", t.Ms - l.O.SpawnMillis);
                            if (end.Length > 0) Count(l.Type + " -> " + e.TypeName + " on its removal tick" + end);
                        }
                }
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
                        if (tp.HasValue) { l.DashFrom = oc.Pos; l.DashTo = tp.Value; l.HasDash = true; var dv = tp.Value - oc.Pos; if (V2.Len(dv) > 1e-3f && V2.Len(ko.State.Vec("Direction")) < 1e-3f) ko.State["Direction"] = V2.Norm(dv); }
                    }
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts
                foreach (var l in live.Values.ToList())
                {
                    if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
                    if (l.O != null && l.P != null && l.P.Def.Piercing)
                        while (l.PierceSeen < l.P.PierceHits.Count)
                        {
                            var ptid = l.P.PierceHits[l.PierceSeen++]; var pview = ctx.Views.FirstOrDefault(v => v.Id == ptid);
                            if (pview.Id == ptid) { ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, pview, l.P.Position); }
                        }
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
                        bool grabType = !l.Grabbed;   // first recorded dash hit: scores the host contact predictor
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
                CounterTriggers(ctx, t, live, anyOwner, chars);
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
                        // Berserk trance: a payload-less removal before Duration is the counter trigger (host event = recorded trigger)
                        if (l.S is BerserkTranceScript && rem.Fields.Count == 0)
                        {
                            bool seen = l.O.Get("gateHitTick", -1) == t.Number;
                            T.Add("(host) BerserkTrance trigger: direct hit found in the recording|seen", seen);
                            var by = l.O.Get("gateHitBy", default(EntityId)); Vector2 hp; ctx.TryPosition(l.O.Owner, out hp);
                            var view = seen ? ctx.Views.FirstOrDefault(v => v.Id == by) : ctx.Views.Where(v => v.Team != l.O.Team && !v.IsDead).OrderBy(v => V2.Dist(v.Position, hp)).FirstOrDefault();
                            var hi = seen ? l.O.Get("gateHitInfo", default(KitHitInfo)) : new KitHitInfo { Source = view.Id, At = view.Position };
                            ctx.Effects.Add(Marker(l)); l.S.OnNegated(ctx, l.O, view, hi);
                            why = KitRemoveReason.Triggered;
                        }
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, rook, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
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
            Out.WriteLine(rn + ": Glutton " + string.Join(",", rook) + " ticks " + ticks + " scripted objects " + objects + " releases " + releases.Values.Sum());
            foreach (var kv in releases) { int k; TotalReleases.TryGetValue(kv.Key, out k); TotalReleases[kv.Key] = k + kv.Value; }
            if (rook.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "folder", Path.GetDirectoryName(file) }, { "glutton", rook.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "releases", releases }, { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => Name(cat, x)).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }
    static readonly HashSet<EntityId> DamageSynced = new HashSet<EntityId>();
    static readonly SortedDictionary<string, int> TotalReleases = new SortedDictionary<string, int>(StringComparer.Ordinal);

    /// <summary>Host events for live Berserk trances (DirectHitCounter): an enemy melee hit list that names the holder, or an enemy projectile removed
    /// with Target = holder, is reported as OnNegated(attacker).</summary>
    static void CounterTriggers(Ctx ctx, ReplayTick t, Dictionary<EntityState, Live> live, Dictionary<EntityId, EntityId> anyOwner, Dictionary<EntityId, Char> chars)
    {
        foreach (var l in live.Values.ToList())
        {
            if (l.O == null || !(l.S is BerserkTranceScript)) continue;
            var holder = l.O.Target.IsNone ? l.O.Owner : l.O.Target;
            var events = new List<KeyValuePair<EntityState, KitHitInfo>>();
            foreach (var e in t.Spawned.Concat(t.Updated))
            {
                RetailType rt; if (!ctx.Cat.TryGet(e.TypeId, out rt) || !MeleeDef.IsMelee(rt) || !Hits(e).Contains(holder)) continue;
                events.Add(new KeyValuePair<EntityState, KitHitInfo>(e, new KitHitInfo { SourceObject = Id(e), SourceType = e.TypeId, IsMelee = true }));
            }
            foreach (var r in t.Removed)
            {
                if (r.Final == null) continue; RetailType rt; if (!ctx.Cat.TryGet(r.Final.TypeId, out rt) || !rt.Is("Projectile")) continue;
                var tf = r.Record.Fields.FirstOrDefault(x => x.Name == "Target"); if (tf == null || ParseId(tf.Value.ToString()) != holder) continue;
                events.Add(new KeyValuePair<EntityState, KitHitInfo>(r.Final, new KitHitInfo { SourceObject = Id(r.Final), SourceType = r.Final.TypeId, IsProjectile = true }));
            }
            foreach (var ev in events)
            {
                EntityId a; if (!anyOwner.TryGetValue(Id(ev.Key), out a) || a == l.O.Owner) continue;
                Char ac; if (!chars.TryGetValue(a, out ac) || ac.Team == l.O.Team) continue;
                var view = ctx.Views.FirstOrDefault(v => v.Id == a); if (view.Id != a) continue;
                var hi = ev.Value; hi.Source = a; hi.At = view.Position;
                Count("BerserkTrance negation source " + ev.Key.TypeName);
                l.O.Scratch["gateHitTick"] = t.Number; l.O.Scratch["gateHitBy"] = a; l.O.Scratch["gateHitInfo"] = hi;
            }
        }
    }

    static float DashRadiusScale = 1f;
    /// <summary>Host dash contact reach = Radius + ForwardRange (Rush 0.7 + 0.3) + the target body.</summary>
    static bool ContactAddsForwardRange = true;
    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        if (p[0] == "ContactAddsForwardRange") { ContactAddsForwardRange = p.Length < 2 || p[1] == "1"; return; }
        if (p[0] == "DashRadiusScale") { DashRadiusScale = float.Parse(p[1], Inv); return; }
        if (p[0] == "ContactPrevStep") { ContactPrevStep = p.Length < 2 || p[1] == "1"; return; }
        var f = typeof(RookKit.Measured).GetField(p[0]);
        if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Dash body contact predictor: this tick's owner step a->b within Radius (else FakeRadius) * scale + the target's SpellCollisionRadius.</summary>
    static int Contact(Live l, Vector2 a, Vector2 b, IReadOnlyList<CharacterView> chars)
    {
        float r = l.O.Type.Single("Radius", 0); if (r <= 0) r = l.O.Type.Single("FakeRadius", 0); r *= DashRadiusScale;
        if (ContactAddsForwardRange) r += l.O.Type.Single("ForwardRange", 0);   // measured: reach = Radius 0.7 + ForwardRange 0.3 (scale sweep best at x1.4)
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
            c.ShieldPrev = F(e, "Shield", c.ShieldPrev); c.HpPrev = F(e, "Health", c.HpPrev); c.MoveSpeed = F(e, "MovementSpeed", c.MoveSpeed);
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
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) { "CrushingBlow", "CrushingLeap", "Rush", "RushBerserk", "RookBall", "RookBallLast", "RagingRookBall", "BerserkTrance", "EatBuff",
        "TremorChannel", "TremorLeap1", "TremorLeap2", "TremorLeap3", "RecastBuff", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell", "ArenaInventoryManagerBuff" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> rook, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, RookData D, Dictionary<EntityState, Live> live)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<Char, double> incoming = c => chars.Values.Where(x => x.Team != c.Team && !double.IsNaN(x.DmgStat)).Sum(x => Math.Max(0, F(x.E, "Damage", x.DmgStat) - x.DmgStat));

        foreach (var a in rook)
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
                if (Debug) Out.WriteLine("DBGDMG " + Rec + " t" + t.Number + " " + dk + " dd " + dd.ToString("0.###") + " pd " + pd.ToString("0.###") + " " + string.Join(" ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount.ToString("0.###") + "(" + kv.Value.Note + ")")));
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
            { int rr = (int)F(c.E, "Rage", -1); if (rr >= 0 && c.RecRage >= 0 && rr != c.RecRage) Count("Rage " + c.RecRage + "->" + rr + " causes [" + string.Join(",", mine.Select(kv => kv.Key).Distinct()) + "]"); if (rr >= 0) c.RecRage = rr; }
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
                    var spec = SpecFor(live, ef); var inp = Vec(tk.E, "InputDirection") ?? default(Vector2); float ms = (float)F(tk.E, "MovementSpeed", double.IsNaN(tk.MoveSpeed) ? DefaultMoveSpeed(cat, tk.E.TypeId) : tk.MoveSpeed); if (ms <= 0) ms = (float)DefaultMoveSpeed(cat, tk.E.TypeId);
                    if (spec != null && V2.Len(inp) > 0.5f && KnockbackRules.UseInputInfluence && ef.Note != "inward" && ef.Note != "noInput") { var u = V2.Norm(inp); float k = spec.InputOffset(ms, ef.Amount, ef.Duration); err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount + u * k); }
                    Measure(kv.Key + " " + bname + " TargetPosition error (m)", err);
                    Measure(kv.Key + " " + bname + " |TargetPosition - P0post| (m)", V2.Dist(tp.Value, p0));
                    {
                        var push = tp.Value - p0; float pl = V2.Len(push);
                        if (pl > 0.05f)
                        {
                            Func<Vector2, double> ang = v => V2.Len(v) < 1e-3f ? double.NaN : Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(push / pl, V2.Norm(v))))) * 180 / Math.PI;
                            Measure(kv.Key + " " + bname + " push angle vs predicted dir (deg)", ang(ef.Direction));
                            Char oc2; if (chars.TryGetValue(ef.Source, out oc2)) { Measure(kv.Key + " " + bname + " push angle vs ownerPost->target (deg)", ang(p0 - CurrentPos(oc2))); Measure(kv.Key + " " + bname + " push angle vs ownerPre->target (deg)", ang(p0 - oc2.Pos)); }
                            if (Debug) Out.WriteLine("DBGKB " + Rec + " t" + t.Number + " " + kv.Key + " push " + pl.ToString("0.00") + " angPred " + ang(ef.Direction).ToString("0") + " P0 " + p0 + " pre " + tk.Pos + " TP " + tp.Value + " dir " + ef.Direction + " owner " + (oc2 != null ? CurrentPos(oc2) + " pre " + oc2.Pos : "") + " note " + ef.Note + " inp " + inp + " ms " + ms + " along " + V2.Dot(push, ef.Direction).ToString("0.00") + " across " + (push.X * ef.Direction.Y - push.Y * ef.Direction.X).ToString("0.00") + " inpAlong " + (V2.Len(inp) > 0.5f ? V2.Dot(V2.Norm(inp), ef.Direction).ToString("0.00") : "-") + " k " + (spec != null ? spec.InputOffset(ms, ef.Amount, ef.Duration).ToString("0.00") : "-"));
                        }
                    }
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " " + bname + " err " + err.ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || CastObjects.Contains(e.TypeName)) continue;
            if (!cat.Types.Any(x => false) && !RookAbility(cat, TypeRef(e, "AbilityType"))) { T.Add("(foreign owner chain)|recall " + e.TypeName, true); continue; }
            int ab = TypeRef(e, "AbilityType"); string abn = Name(cat, ab);
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn + " dur " + F(e, "Duration", -1));
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            bool rec = removedBy.Keys.Any(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec, "t" + t.Number + " predicted consume of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
        }
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ReduceCooldown)) T.Add("(cooldown, not on the wire)|" + kv.Key + " " + kv.Value.Note, true);
    }

    /// <summary>Damage / Shield / Health stats arrive at 0.1 precision.</summary>
    const double StatTol = 0.101;
    static double DurTol = 0.006;
    /// <summary>Synced Duration is the value floored to 0.01 (0.398 -> 0.39, 0.649 + 0.25 -> 0.89).</summary>
    static bool DurOk(double rec, double pred) { return Math.Abs(rec - pred) < DurTol || Math.Abs(rec - Math.Floor(pred * 100 + 1e-4) / 100) < 0.002; }
    static bool ContactPrevStep = false; static int DbgN;
    /// <summary>Host counter rule for the replay: DirectHitCounter / Trance templates and named negation buffs seen negating Rook's hits.</summary>
    static readonly HashSet<string> CounterNames = new HashSet<string>(StringComparer.Ordinal) { "Parry", "DivineShieldBuff", "ArcaneBarrierBuff", "SkyStrikeCounter" };
    static bool IsCounterType(RetailType t) { return CounterNames.Contains(t.Name) || (t.Is("DirectHitCounter") && !t.Is("DirectionalShield")) || t.Is("Trance"); }
    /// <summary>Targets whose damage does not count in the attacker's Damage stat (scored by their Health drop instead).</summary>
    static readonly HashSet<string> NoStatTypes = new HashSet<string>(StringComparer.Ordinal) { "ArenaDummy" };
    static bool RookAbility(RetailCatalog cat, int id) { RetailType t; return id != 0 && cat.TryGet(id, out t) && t.Path != null && t.Path.StartsWith(RookData.Folder, StringComparison.Ordinal); }
    static string LeapTP(Dictionary<EntityState, Live> live, EntityId cause) { foreach (var l in live.Values) if (l.O != null && l.O.Id == cause) return l.O.State.Has("TargetPosition") ? l.O.State.Vec("TargetPosition").ToString() + " dir " + (l.O.State.Has("Direction") ? l.O.State.Vec("Direction").ToString() : "") : "-"; return "gone"; }
    static string TypeNameOf(Dictionary<EntityId, Char> chars, EntityId id) { Char c; return chars.TryGetValue(id, out c) ? c.E.TypeName : "?"; }
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }
    /// <summary>Host: a character whose MovementSpeed was never synced to the recorder moves at its type default (knockback input influence).</summary>
    static double DefaultMoveSpeed(RetailCatalog cat, int typeId) { RetailType t; RetailState s; return cat.TryGet(typeId, out t) && t.TryState("MovementSpeed", out s) ? s.DefaultFloat : 0; }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"Pummel","Strikes","script","melee hit list (Strikes, recorded TargetsHit); Damage 10 + EnergyGain 4 per character hit (x1.2 on ArmorBreak targets); Crushing Blow cooldown -0.5 per swing hit; PummelRush: Rush cooldown -0.4 (cooldowns not on the wire); no knockback (KnockbackForce unused)","Pummel"},
        new[]{"PummelSecond","Strikes","script","second swing of the combo; same script","PummelSecond"},
        new[]{"PummelBerserk","Strikes","script","Berserk swings (PummelBerserk / PummelBerserkSecond, ability swap by BerserkBuff Ability1Change); same script, same Damage 10","PummelBerserk;PummelBerserkSecond"},
        new[]{"CrushingBlow","Movement","script","TravelBuff hop; landing at age >= Duration 0.5 (effects recorded at 509 ms median): enemies within Radius 1.6 + body of TargetPosition + Direction x Offset 2.3: Damage 18 (+RookSmash 4) + EnergyGain 6, Stun 0.4 (Squash 0.5), ArmorBreak 3 s on every hit, knockback 0.3/0.15 owner->target","CrushingBlow;CrushingLeap"},
        new[]{"Rush","Movement","script","Dash (piercing; Rush, RushBerserk, RookBall, RookBallLast, RagingRookBall); contact: Damage 14 + 12 x travelled / 13.5 m (14 below 1 m, 26 from 9.5 m; travelled = owner post-move pose - dash start), EnergyGain 8, Stun 0.4, knockback 1.2/0.2 along the dash with no input influence; Frenzy: BerserkBuff 1.5 s once per dash","Rush;RushBerserk;RookBall;RookBallLast;RagingRookBall"},
        new[]{"BerserkTrance","Effects","script","Trance counter 1 s; a negated hit (payload-less removal before Duration) gives BerserkBuff 3 s + BerserkShield 1 s on Rook and ends the trance; natural end (Duration payload) gives nothing; WarCry: Slow 0.5 / 3 s within 3","BerserkTrance;recall:BerserkShield"},
        new[]{"BerserkBuff","Effects","exception","Berserk state (AttackSpeedFactor 0.33, HasteFactor 0.4, ability swaps Pummel/Rush/BoulderToss): from BerserkTrance (3 s) and Frenzy (1.5 s); folds are Effects / Rites","recall:BerserkBuff"},
        new[]{"Smack","Strikes","script","AreaMelee hit list; Damage 6 + KnockbackWallEffect 6/0.45 along the aim (input influence applies); map sweep along the push: Incapacitate 2.2 s at the wall time on the KnockbackWallEffect curve","Smack;recall:Incapacitate"},
        new[]{"BoulderTossThrow","Strikes","script","Throw; landing on the throw removal (814 ms): enemies within Radius 1.9 + body of TargetPosition: Damage 16 + EnergyGain 7, knockback 3.2/0.25 centre->target (+ input influence at the target's MovementSpeed); Crag: GradualSlow 1.5 s (never without Crag); Crumble: ArmorBreak 3 s","BoulderTossThrow"},
        new[]{"MeatBolt","Projectile","script","flight = Projectile; hit Damage 24, Slow 0.5 / 2 s, knockback 0.5/0.1 along the flight","MeatBolt"},
        new[]{"EatBuff","Effects","script","InitHealing 16 on spawn + Healing 20 over 4 ticks / 4 s (KitTicks)","EatBuff"},
        new[]{"TremorLeap","Movement","script","ultimate: TremorChannel spawns TremorLeap1/2/3 (Damage 24/30/36); each landing spawns a piercing TremorShockwave (Range 10) that deals that leap's Damage to every enemy it passes (Projectile PierceHits); Earthquake ArmorBreak 4 s","TremorLeap1;TremorLeap2;TremorLeap3;TremorShockwave"},
    };
    static readonly string[][] RiteTable = {
        new[]{"PummelRushUpgrade","script","PummelScript: ReduceCooldown Rush 0.4 per swing hit (cooldowns are not on the wire: counted, not scored)"},
        new[]{"WeaponBreakUpgrade","exception","CrushingBlow already applies ArmorBreak without the rite; Amplify stays x1.2 with it (Pummel 12 on ArmorBreak targets of a WeaponBreak Rook); WeaponBreakFactor 0.25 effect not identified"},
        new[]{"RookSmashUpgrade","script","CrushingBlowScript: +BonusDamage 4 (22 per hit)"},
        new[]{"EnduranceUpgrade","generic","Rush cooldown -1 (cast pipeline)"},
        new[]{"RagingBullUpgrade","generic","Berserk swaps Rush to RushBerserkAbility (BerserkBuff Ability3Change: Rites engine); RushScript drives RushBerserk; no v409 user"},
        new[]{"FrenzyUpgrade","script","RushScript: BerserkBuff FrenzyDuration 1.5 on the first dash hit"},
        new[]{"MadnessUpgrade","generic","BerserkBuff haste bonus (Effects fold)"},
        new[]{"GiantUpgrade","generic","BerserkBuff size factor (Effects fold); no damage change observed (Berserk Pummel 10)"},
        new[]{"WarCryUpgrade","script","BerserkTranceScript: Slow 0.5 / 3 s on enemies within WarCryRadius 3 at the trigger; no v409 user"},
        new[]{"CragUpgrade","script","BoulderTossScript: GradualSlow 1.5 s (the base throw applies none)"},
        new[]{"CrumbleUpgrade","script","BoulderTossScript: ArmorBreak CrumbleDuration 3 s (7/7)"},
        new[]{"EarthquakeUpgrade","script","TremorShockwaveScript: ArmorBreak EarthquakeDuration 4 s; no v409 user"},
        new[]{"CrushingLeapUpgrade","generic","ability swap to CrushingLeapAbility (Rites engine); CrushingBlowScript drives CrushingLeap; no v409 user"},
        new[]{"RookBounceUpgrade","generic","ability swap to RookBallAbility (Rites engine); RushScript drives RookBall / RookBallLast (bounce = Movement)"},
        new[]{"SquashUpgrade","script","CrushingBlowScript: Stun SquashDuration 0.5 instead of 0.4; no v409 user"},
    };
    static readonly List<string> Findings = new List<string> {
        "Rook's retail folder is Characters\\Glutton (champion type Glutton 1318732017 = ledger id). No v410 recording has a Glutton; 8 v409 recordings do (6 installed ClientReplays + 2 in Old\\409\\ClientReplays; RookGate --discover). Decoded with dataserver/data/v409 (NetworkSchema.LoadClient, GameplayVersion 409); constants from the v410 RetailCatalog.",
        "ArmorBreak (Amplify) is applied by every Crushing Blow landing hit (BuffDuration 3; 123/127 recorded ArmorBreak spawns explained) and multiplies Rook's damage on that target by 1 + CrushingBlow.AmplifyFactor 0.2 (Pummel 12, Smack 7.2, Boulder 19.2, Rush x1.2); the landing's own damage is not amplified (same tick). Two ArmorBreaks do not stack.",
        "Crushing Blow: effects at age 509 ms (Duration 0.5) on the tick age >= Duration; the slam centre is TargetPosition + Direction x Offset 2.3 (centre at TargetPosition: 35/127 recorded ArmorBreaks explained; half Offset 88/127; full Offset 123/127). Knockback pushes owner -> target (0.02 m median error; slam centre -> target 35 deg off).",
        "Rush contact damage: Damage + (DamageMax - Damage) x travelled / 13.5 m, where travelled = owner post-move pose on the contact tick - dash start; below MinRangeDamageTreshhold 1 m it is Damage, from MaxRangeDamageTreshhold 9.5 m it jumps to DamageMax 26 (89/92 single hits; (travelled-1)/8.5 and travelled/Range do not fit). Rush/RookBall knockback is along the dash direction (0.2 deg) with no input influence (0.008 m median); every hit also stuns 0.4 s (DebuffType).",
        "Berserk (Q): BerserkTrance ends with a Duration payload when nothing hits it (52) and payload-less when it counters (63); only the counter grants BerserkBuff 3 s + BerserkShield 1 s (62/63, 63/63). The negated hit itself is in the recording (enemy melee TargetsHit / projectile removal Target) for 25/63 triggers, so the gate uses the recorded trigger as the host event.",
        "Boulder Toss: effects on the throw removal at age 814 ms (TimeUntilHit 0.8); GradualSlow only with the Crag rite (82/82; 0/25 for Rooks without Crag, although the base throw inherits BuffType GradualSlow / BuffDuration 1). Knockback 3.2/0.25 centre -> target with full input influence; the recorder rarely receives the target's MovementSpeed (0), so the host uses the type default (TargetPosition error 0.87 -> 0.08 m median).",
        "Smack: KnockbackWallEffect 6/0.45 along the aim; TargetPosition is not clamped at walls. The wall Incapacitate (2.2 s) arrives earlier than linear distance/Range timing (2-4 ticks); timing on the DisplacementDef curve explains 6/14 recorded Incapacitates, the rest are walls the sweep misses or finds too late.",
        "Tremor: TremorChannel spawns TremorLeap1/2/3; the landing area deals nothing (0/13 with Radius 2.5); each leap landing spawns a piercing TremorShockwave (40 for 46 leaps) whose PierceHits / LastTargetHit take the leap's Damage 24/30/36 (30/33).",
        "Eat (EX M1): EatBuff InitHealing 16 on spawn and 4 ticks of 5 over 4 s (121/131 exact without incoming damage); MeatBolt (EX E) only 3 casts in v409.",
        "Host dash contact (gate-side predictor, not a kit rule): reach = Radius 0.7 + ForwardRange 0.3 + target body on the owner's step (radius scale sweep: x1.0 80/138, x1.3 110, x1.4 114, x1.6 93).",
        "Open: Smack wall Incapacitate 8/14 unexplained; Smack TargetPosition 11/31 outside 0.35 m (input influence of KnockbackWallEffect); Crushing Blow 9/124 predicted hits that did not land (airborne / counter / object targets such as MrStumpy, RiteOfMap objects) and some recorded 44 for one predicted 22; Eat ticks 10/131 off; '(none predicted)|energy' 257 rises are hits the recorder did not see (Rush contacts without a visible buff, objects of hidden Rooks) and round-start energy.",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Effects/Vitals: an Amplify fold - ArmorBreak (template Amplify) raises damage taken by the applier's AmplifyFactor (CrushingBlow / Crumble / Earthquake 0.2); the factor lives on the applying object, not on the buff type, so ApplyBuff.Amount should seed it (RookData.Amplify does it by hand).",
        "Movement/KnockbackRules: knockbacks created by a Dash carrier (Rush, RookBall) take no input influence; KnockbackWallEffect TargetPosition is not wall-clamped and its wall Incapacitate should fire at the curve time (DisplacementDef.Shape) - a shared wall-collision event would replace the SmackScript sweep.",
        "Movement/Displacement (Dash): expose distance travelled since the dash start on the live dash (Rush damage scales with it); hosts must call OnMoved on the contact tick (RushScript emits the damage there).",
        "Components/Projectile: hosts must report piercing hits (TremorShockwave) per target from Projectile.PierceHits (same as Blossom ForceOfNatureProjectile).",
        "Host contract: BerserkTrance needs OnNegated for every negated direct hit (melee, projectile, area) on its holder; the recording shows a counter trigger whose hit is not visible to the recorder for 38/63 triggers.",
        "KitApi (optional): a 'TravelBuff landed' hook (OnLanded) would replace the age >= Duration checks the Crushing Blow / Tremor scripts (and Bakko's leaps) each carry.",
        "Gate tooling: shared v409 replay discovery (RookGate --discover scans every v409 recording for a champion type) and a host MovementSpeed fallback (type default when the recorder never got the field) for knockback input influence.",
    };

    /// <summary>Measured switches: default kit-table rate 4475/4662 (95.99%) vs each alternative (RookGate --variant name=value, full v409 run).</summary>
    static readonly string[][] Alternatives = {
        new[]{"ArmorBreakAmplifies=0","4395/4662 (94.27%)"}, new[]{"CrushingOffsetScale=0","3667/3877 (94.58%); recall ArmorBreak 35/127, Stun 129/221"}, new[]{"CrushingOffsetScale=0.5","4154/4361 (95.25%); recall ArmorBreak 88/127"},
        new[]{"CrushingPushFromOwner=0","4443/4662 (95.3%)"}, new[]{"RushDamageByDistance=0","4375/4662 (93.84%)"}, new[]{"RushDamageDistance=11.5","4383/4662 (94.02%)"},
        new[]{"RushPushFrom=1 (owner->target)","4430/4662 (95.02%)"}, new[]{"RushPushFrom=2 (perpendicular)","4376/4662 (93.87%)"}, new[]{"DashKnockbackNoInput=0","4382/4662 (93.99%)"},
        new[]{"RushStuns=0","4273/4457 (95.87%); leaves 96 recorded Rush Stuns unexplained"}, new[]{"BerserkOnTrigger=0 (buff at every trance end)","4475/4786 (93.5%)"},
        new[]{"TremorDamageByShockwave=0 (landing area Radius 2.5)","4475/4675 (95.72%); leap damage 0/13"}, new[]{"GradualSlowNeedsCrag=0","4475/4687 (95.48%)"},
        new[]{"SmackWallUseCurve=0 (linear time)","4460/4655 (95.81%); Incapacitate 1/13"}, new[]{"SmackWallIncapacitate=0","4457/4641 (96.04%) but 13/14 recorded Incapacitates unexplained (recall rows are counted only when explained)"},
        new[]{"CrushingBlowAlwaysArmorBreak=0","4267/4446 (95.97%); 172 recorded ArmorBreaks unexplained, damage x1.2 folds lose their source"}, new[]{"PummelKnockback=1","4475/4957 (90.28%)"},
        new[]{"AreaAddsBody=0","3974/4173 (95.23%)"}, new[]{"LeapLookAhead=1","3408/4201 (81.12%)"}, new[]{"ContactAddsForwardRange=0 (host)","4446/4662 (95.37%); contact 80/138 vs 114/138"},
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
        var others = cat.Types.Where(x => x.Path != null && x.Path.StartsWith(RookData.Folder, StringComparison.Ordinal) && !listed.Contains(x.Name)).OrderBy(x => x.Name)
            .Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "Glutton" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : "unclassified" },
                { "note", x.Is("Ability") ? "ability row: release timing/energy/cooldown by the Cast library (cast gate)" : "" } }).ToList();
        var rites = RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] } }).ToList();
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = RookKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(RookKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Rook kit scripts (dataserver/Kits/Rook; retail folder Characters\\Glutton) replay-seeded against every v409 recording with a Glutton (no v410 recording has Rook; v409 gameplay = v410). Decoded with the v409 schema (dataserver/data/v409), scored against v410 catalog constants. Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; melee hit lists use the recorded TargetsHit; piercing shockwave hits use the Projectile component PierceHits; dash contacts use the first recorded Rook-owned buff of that ability on the enemy; the Berserk trigger is the recorded payload-less BerserkTrance removal." },
            { "summary", new Dictionary<string, object> { { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "releases", TotalReleases }, { "replays", replays }, { "measuredSwitches", measured }, { "measuredAlternatives", Alternatives.ToDictionary(a => a[0], a => (object)a[1]) }, { "kitTable", table }, { "riteTable", rites }, { "otherObjects", others }, { "checks", T.Json() }, { "distributions", dist },
            { "removalPayloads", Counts }, { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes; '(cooldown, not on the wire)' counts cooldown reductions (cooldowns are not synced); '(host) ...' rows check host-event inputs (not kit rules); 'Rage a->b' counts list recorded Glutton Rage field changes (not modelled: no Rook ability uses Rage in v409). recall:* rows count recorded Rook-owned spawns / consumptions explained by a prediction on the same tick." } };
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
