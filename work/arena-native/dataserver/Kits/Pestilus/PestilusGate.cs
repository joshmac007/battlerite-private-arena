// PestilusGate.exe [gameRoot] [out.json|-] [--replays a,b] [--variant name=value ...]
// Replay-seeded gate for the Pestilus kit scripts (Kits/Pestilus/PestilusKit.cs; retail folder Characters\BloodPriest, champion type BloodPriest).
// Pestilus is not in any v410 recording; the evidence is the 8 installed v409 recordings with a BloodPriest, decoded with the v409 data in
// dataserver/data/v409 (NetworkStructure.bin + Gameplay.go.bin; outputs/Data host - v409 round trip.json: 5,655,738/5,655,738 entries bit-identical,
// gameplay identical to v410). The retail catalog (constants) is v410: the v409->v410 diff has no BloodPriest constant change.
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Pestilus-owned object a script drives (state
// seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like MatchSim would, and compares the emitted
// KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Pestilus vs his Damage stat rise
//   energy   : predicted EnergyGain vs his Energy rise (ticks where Energy fell = EX spend are skipped)
//   heal     : predicted Heal on a character vs its Health rise (exact on ticks without other changes; else consistency)
//   shield   : predicted Shield grant vs the holder's Shield rise
//   buffs    : predicted ApplyBuff (target, type) vs recorded Pestilus-owned buff spawns on that target this tick (+ Duration)
//   knockback: predicted Knockback vs recorded spawn (type, Duration, TargetPosition distance)
//   spawn    : predicted Spawn (Queen, lesser egg, scatter moths, InfestSecond) vs recorded owned spawn of that type this tick (+ position)
//   recall   : recorded Pestilus-owned buff/object spawns explained by a prediction on the same tick
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded
// Hit inputs (the host's component events): projectile hits = recorded removal Target (flight scored separately).
// Report: outputs/Data host - Pestilus kit gate.json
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
using DataHost.Kits.Pestilus;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class PestilusGate
{
    static TextWriter Out;
    static readonly string[] V409 = { "240325-063225", "240402-045454", "240402-050117", "240724-045057", "240725-044814", "250728-055002", "250728-065223", "251029-045443" };
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, RangeEndPayload = -1913042087, ShieldBrokenPayload = -194620140;
    const string Champion = "BloodPriest";
    static NetworkSchema Schema;
    static int SwarmAbility;

    public static int Entry(string[] args, string root)
    {
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        System.Threading.Thread.CurrentThread.CurrentCulture = Inv;
        RetailRuntime.Install(root);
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
        if (!pass && detail != null) { detail = Rec + " " + detail; List<string> l; if (!Fails.TryGetValue(obj + "|" + check, out l)) Fails[obj + "|" + check] = l = new List<string>(); if (l.Count < 12) l.Add(detail); }
    }
    static readonly SortedDictionary<string, List<double>> Dist = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
    static void Measure(string k, double v) { List<double> l; if (!Dist.TryGetValue(k, out l)) Dist[k] = l = new List<double>(); l.Add(v); }

    // ------------------------------------------------------------ mirrors
    sealed class Char
    {
        public EntityState E; public EntityId Id; public int Team; public float Radius = 0.5f;
        public Vector2 Pos; public bool HasPos; public Vector2? Aim;
        public double Health = double.NaN, Shield = double.NaN, DmgStat = double.NaN, Energy, Damage; public bool HaveStats;
        public bool Dead, UnHitable, Immaterial;
        public List<KeyValuePair<string, KitEffect>> Pending = new List<KeyValuePair<string, KitEffect>>();
        public bool Visible { get { var m = E.Movement; return m == null || (m.LastSnapshotHadPosition && m.IsInLineOfSight); } }
    }
    sealed class Ctx : IKitContext, IKitWorld
    {
        public bool TryCharacter(EntityId id, out KitCharacterInfo info)
        {
            Char c; info = default(KitCharacterInfo); if (!Chars.TryGetValue(id, out c) || double.IsNaN(c.Health)) return false;
            info = new KitCharacterInfo { Id = id, TypeId = c.E.TypeId, Team = c.Team, Health = (float)c.Health, MaxHealth = (float)F(c.E, "MaxHealth", 0), MaxRecoveryHealth = (float)F(c.E, "MaxRecoveryHealth", 0), Shield = double.IsNaN(c.Shield) ? 0 : (float)c.Shield, Energy = (float)F(c.E, "Energy", 0), IsDead = c.Dead };
            return true;
        }
        public IEnumerable<KitObject> Objects(EntityId owner, EntityId target, int typeId) { return Enumerable.Empty<KitObject>(); }
        public bool TryObject(EntityId id, out KitObject obj) { obj = null; return false; }
        public bool IsCountering(EntityId target, EntityId attacker, int sourceType) { return false; }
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
        public bool TryPosition(EntityId id, out Vector2 p) { Char c; p = default(Vector2); if (!Chars.TryGetValue(id, out c)) return false; if (PostMove) { var cp = CurrentPos(c); if (cp.HasValue) { p = cp.Value; return true; } } if (c.HasPos) { p = c.Pos; return true; } return false; }
        public Vector2? AimOf(EntityId c) { Vector2 v; return Aim.TryGetValue(c, out v) ? v : (Vector2?)null; }
        public void Emit(KitEffect e) { Effects.Add(e); }
    }
    sealed class Live
    {
        public EntityState E; public KitObject O; public KitScript S; public string Type; public Projectile P; public EntityId Owner;
    }

    static string FindReplay(string rn)
    {
        foreach (var dir in new[] { RetailPaths.Replays, Path.Combine(RetailPaths.GameRoot, @"Old\409\ClientReplays") })
        {
            if (!Directory.Exists(dir)) continue;
            var f = Directory.GetFiles(dir, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn));
            if (f != null) return f;
        }
        return null;
    }

    static int Run(string[] args, string root)
    {
        var replays = V409;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--replays") replays = args[i + 1].Split(',');
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--variant") SetVariant(args[i + 1]);
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && (args[i - 1] == "--replays" || args[i - 1] == "--variant"))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Pestilus kit gate.json");
        string data = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
        Schema = NetworkSchema.LoadClient(data, new NetworkSchemaOptions { GameplayVersion = 409 });

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        PestilusKit.Install(cat);
        var D = PestilusKit.Data;
        SwarmAbility = cat.FindAll("SwarmAbility").Select(x => x.Id).FirstOrDefault();
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(PestilusData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var replayInfo = new List<object>();

        foreach (var rn in replays)
        {
            var file = FindReplay(rn);
            if (file == null) { Out.WriteLine("missing " + rn); continue; }
            var hdr = ReplayReader.ReadHeader(file); Rec = rn;
            if (hdr.GameplayVersion != 409) { Out.WriteLine(rn + ": GameplayVersion " + hdr.GameplayVersion + ", skipped"); continue; }
            MapGeometry map = null;
            try { map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12"); map.SetCollision(MapGeometry.SpawnBlock, false); } catch (Exception ex) { Out.WriteLine(rn + ": no map geometry (" + ex.GetBaseException().Message + ")"); }
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, Schema).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, Schema);
            var chars = new Dictionary<EntityId, Char>(); var pest = new HashSet<EntityId>();
            var rites = new Dictionary<EntityId, HashSet<int>>(); var buffs = new Dictionary<EntityId, List<KitBuffView>>();
            var buffEnt = new Dictionary<EntityState, KitBuffView>();
            var owned = new Dictionary<EntityId, EntityId>();   // object -> Pestilus champion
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
                        var c = new Char { E = e, Id = Id(e), Radius = ct != null && ct.TryState("SpellCollisionRadius", out rs) ? (float)rs.DefaultFloat : 0.5f, Team = (int)F(e, "Team", 0) }; chars[c.Id] = c;
                        var sp = Vec(e, "Position"); if (sp.HasValue) { c.Pos = sp.Value; c.HasPos = true; }
                        if (e.TypeName == Champion) pest.Add(c.Id);
                        CharType[c.Id] = e.TypeName + "/t" + c.Team;
                    }
                foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                ctx.Views.Clear();
                foreach (var c in chars.Values)
                    ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable, IsImmaterial = c.Immaterial });
                if (pest.Count == 0) { Advance(chars, t); continue; }
                foreach (var e in t.Spawned.Concat(t.Updated))
                    if (e.TypeName == "BattleriteStateSystem")
                    {
                        var o = Ref(e, "Owner"); if (o == null || !pest.Contains(o.Value)) continue;
                        var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                        var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                        if (s.Count > 0) rites[o.Value] = s;
                    }
                foreach (var f in pest) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue) ctx.Aim[f] = fc.Aim.Value; }

                // --- observations this tick
                var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                foreach (var e in t.Spawned)
                {
                    var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                    if (o == null) continue;
                    EntityId champ;
                    if (pest.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
                    owned[Id(e)] = champ; spawnedOwned.Add(e);
                    if (e.Has("Target") && Ref(e, "Target") != null && e.Has("Duration")) spawnedBuffs.Add(e);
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
                    if (ProjectileDef.IsProjectileFamily(type) && kitTypes.Contains(e.TypeId)) StartFlight(e, type, champ, t.Ms, live);
                    if (s == null) continue;
                    var ko = new KitObject { Type = type, Id = Id(e), Owner = champ, Target = Ref(e, "Target") ?? default(EntityId), Team = (int)F(e, "Team", 0), SpawnMillis = t.Ms, AbilityType = TypeRef(e, "AbilityType"), State = StateBag.FromDefaults(type) };
                    if (ko.Team == 0) { Char oc; if (chars.TryGetValue(champ, out oc)) ko.Team = oc.Team; }
                    for (int i = 0; i < e.Schema.Fields.Length; i++) if (e.Seen[i]) Seed(ko.State, e.Schema.Fields[i].Name, e);
                    Live l; if (!live.TryGetValue(e, out l)) live[e] = l = new Live { E = e, Type = type.Name, Owner = champ };
                    l.O = ko; l.S = s; objects++; LastCauseType[ko.Id] = type;
                    ctx.Effects.Add(Marker(l)); s.OnSpawn(ctx, ko); s.OnTick(ctx, ko);
                }
                // 3. contacts: projectile flights + recorded hits
                TickHits.Clear();
                foreach (var l in live.Values.ToList()) if (l.P != null && !l.P.Removed) l.P.Tick(ctx);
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
                        if (tid.HasValue && view.Id == tid.Value) { { Char hc; chars.TryGetValue(tid.Value, out hc); TickHits.Add(l.Type + "->" + TN(tid.Value) + (hc != null ? " hp " + hc.Health + "/" + F(hc.E, "MaxHealth", 0) + " rec " + F(hc.E, "MaxRecoveryHealth", 0) + " now " + F(hc.E, "Health", 0) : "")); } ctx.Effects.Add(Marker(l)); l.S.OnHit(ctx, l.O, view, l.P.Position); }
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
                        string why = rem.Fields.Any(f => f.Hash == WallPayload) ? KitRemoveReason.Wall : rem.Fields.Any(f => f.Name == "Interrupted") ? KitRemoveReason.Interrupted
                            : rem.Fields.Any(f => f.Hash == ReplacedPayload) ? KitRemoveReason.Replaced : rem.Fields.Any(f => f.Name == "LastTick") ? KitRemoveReason.LastTick
                            : rem.Fields.Any(f => f.Name == "Duration") ? KitRemoveReason.Duration : rem.Fields.Any(f => f.Name == "KillerId") ? KitRemoveReason.TargetGone : rem.Fields.Any(f => f.Hash == ShieldBrokenPayload) ? KitRemoveReason.Broken
                            : rem.Fields.Count == 0 ? KitRemoveReason.Expired : KitRemoveReason.Removed;
                        ctx.Effects.Add(Marker(l)); l.S.OnRemoved(ctx, l.O, why);
                    }
                    live.Remove(kv.Key);
                }
                ctx.PostMove = false;
                // 5. compare
                Compare(ctx, t, pest, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live);
                // 6. mirrors
                foreach (var r in t.Removed)
                {
                    if (r.Final == null) continue; KitBuffView bv;
                    if (buffEnt.TryGetValue(r.Final, out bv)) { buffEnt.Remove(r.Final); List<KitBuffView> lst; if (buffs.TryGetValue(bv.Target, out lst)) lst.RemoveAll(x => x.Id == bv.Id); }
                }
                foreach (var e in t.Spawned)
                {
                    var tg = Ref(e, "Target"); if (tg == null || !e.Has("Duration")) continue;
                    var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0), Stacks = (int)F(e, "Stacks", 1) };
                    buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                }
                Advance(chars, t);
            }
            Out.WriteLine(rn + ": BloodPriest " + string.Join(",", pest) + " ticks " + ticks + " scripted objects " + objects);
            if (pest.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "gameplayVersion", hdr.GameplayVersion }, { "bloodPriest", pest.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat);
        return 0;
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        var f = typeof(PestilusKit.Measured).GetField(p[0]);
        if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    static readonly Dictionary<EntityId, RetailType> LastCauseType = new Dictionary<EntityId, RetailType>();
    static KitEffect Marker(Live l) { return new KitEffect { Kind = (KitEffectKind)(-1), Cause = l.O != null ? l.O.Id : Id(l.E), Note = l.Type }; }
    static Vector2? CurrentPos(Char c) { var m = c.E.Movement; if (m != null && m.HasPosition) return m.Position; var fp = Vec(c.E, "Position"); return fp ?? (c.HasPos ? c.Pos : (Vector2?)null); }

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
            var cp = CurrentPos(c); if (cp.HasValue) { c.Pos = cp.Value; c.HasPos = true; }
            var ad = Vec(e, "AimDirection"); if (ad.HasValue && V2.Len(ad.Value) > 0.1f) c.Aim = V2.Norm(ad.Value);
            c.DmgStat = F(e, "Damage", c.DmgStat); c.Health = F(e, "Health", c.Health); c.Shield = F(e, "Shield", c.Shield); c.Team = (int)F(e, "Team", c.Team); c.Radius = (float)F(e, "SpellCollisionRadius", c.Radius);
            c.Dead = F(e, "IsDead", 0) != 0 || F(e, "Health", 1) <= 0; c.UnHitable = F(e, "IsUnHitable", 0) != 0; c.Immaterial = F(e, "IsImmaterial", 0) != 0;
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
        bool range = rem.Fields.Any(f => f.Hash == RangeEndPayload);
        var pr = l.P.Removal;
        string kind = isChar ? "hit" : range ? "rangeEnd" : "other";
        if (kind == "other") { Check(l.Type, "flight:other(consistent)", pr == null || pr.Millis >= t.Ms, "t" + t.Number + " predicted " + pr); return; }
        bool ok = pr != null && pr.Millis == t.Ms && (kind == "hit" ? pr.Kind == RemovalKind.Hit && pr.Target == tid.Value : pr.Kind == RemovalKind.RangeEnd);
        Check(l.Type, "flight:" + kind, ok, "t" + t.Number + " recorded " + kind + (tid.HasValue ? " " + tid : "") + " predicted " + (pr == null ? "none" : pr.ToString()));
    }

    // ------------------------------------------------------------ comparison
    /// <summary>Recorded owned spawns that are cast objects or engine buffs (not kit predictions).</summary>
    static readonly HashSet<string> CastObjects = new HashSet<string>(StringComparer.Ordinal) { "Infest", "InfestSecond", "QueenThrow", "Arachnophobia", "MothProjectile", "Bloodsucker", "ScarabProjectile",
        "ScarabPackBuff", "QueenRecastBuff", "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell", "BloodsuckerLinkEffectEventSpell" };
    static readonly HashSet<string> SpawnRecall = new HashSet<string>(StringComparer.Ordinal) { "Queen", "ArachnophobiaLesser", "LesserMothProjectile", "ShieldScatterProjectile", "ScatterProjectile", "InfestSecond" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> pest, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, PestilusData D, Dictionary<EntityState, Live> live)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }
        Func<EntityId, bool> visible = id => { Char x; return !chars.TryGetValue(id, out x) || x.Visible; };

        // damage / energy on Pestilus's stats
        foreach (var a in pest)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            double dmg = F(c.E, "Damage", 0), en = F(c.E, "Energy", 0);
            if (!c.HaveStats) { c.Damage = dmg; c.Energy = en; c.HaveStats = true; continue; }
            double dd = dmg - c.Damage, de = en - c.Energy;
            var mine = c.Pending.Concat(effects.Where(kv => kv.Value.Source == a && kv.Value.Target != a)).ToList();
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { c.Pending = mine; continue; }
            c.Pending = new List<KeyValuePair<string, KitEffect>>();
            // measured: hits on an ArenaDummy grant energy but do not raise the Damage stat
            foreach (var x in mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage && IsDummy(kv.Value.Target))) T.Add("(dummy target: Damage stat unchanged)|" + x.Key, true);
            mine = mine.Where(kv => !(kv.Value.Kind == KitEffectKind.Damage && IsDummy(kv.Value.Target))).ToList();
            // host emulation (Effects fold): damage taken x (1 + sum AmplifyFactor of the target's live buffs), e.g. InfestEnemyDebuff 0.25
            double pd = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Sum(kv => kv.Value.Amount * (UseAmplify ? Amplify(ctx, cat, kv.Value.Target, kv.Value.Cause) : 1));
            double pe = mine.Where(kv => kv.Value.Kind == KitEffectKind.Energy).Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100);
            var dmgCauses = mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key).Distinct().ToList();
            string dk = dmgCauses.Count == 0 ? "(none predicted)" : dmgCauses.Count == 1 ? dmgCauses[0] : "(mixed)";
            if (pd > 0 || dd > 0.001)
                Check(dk, "damage", Math.Abs(dd - pd) < StatTol, "t" + t.Number + " dDamage " + dd.ToString("0.###") + " predicted " + pd.ToString("0.###") + " [" + string.Join(", ", mine.Where(kv => kv.Value.Kind == KitEffectKind.Damage).Select(kv => kv.Key + ":" + kv.Value.Amount + "->" + TN(kv.Value.Target) + (kv.Value.Note != null ? "(" + kv.Value.Note + ")" : ""))) + "]");
            c.Damage = dmg; c.Energy = en;
        }
        // energy: own EnergyGain effects (Target = owner) compared on the owner's Energy rise
        foreach (var a in pest)
        {
            Char c; if (!chars.TryGetValue(a, out c)) continue;
            if (!EnergyPrev.ContainsKey(a)) { EnergyPrev[a] = F(c.E, "Energy", 0); continue; }
            var mine = effects.Where(kv => kv.Value.Kind == KitEffectKind.Energy && kv.Value.Target == a).ToList();
            List<KeyValuePair<string, KitEffect>> pend; if (EnergyPending.TryGetValue(a, out pend)) { mine = pend.Concat(mine).ToList(); EnergyPending.Remove(a); }
            if (!t.Updated.Contains(c.E) && !t.Spawned.Contains(c.E)) { if (mine.Count > 0) EnergyPending[a] = mine; continue; }
            double en = F(c.E, "Energy", 0), de = en - EnergyPrev[a]; EnergyPrev[a] = en;
            double pe = mine.Sum(kv => kv.Value.Amount);
            double maxE = F(c.E, "MaxEnergy", 100); if (maxE > 0) pe = Math.Min(pe, Math.Max(0, maxE - (en - de)));
            if (de >= -0.001 && (pe > 0 || de > 0.001))
            {
                var ec = mine.Select(kv => kv.Key).Distinct().ToList();
                string ek = ec.Count == 0 ? "(none predicted)" : ec.Count == 1 ? ec[0] : "(mixed)";
                Check(ek, "energy", Math.Abs(de - pe) < 0.01 || (Math.Abs(pe - Math.Round(pe)) > 0.001 && Math.Abs(de - pe) < 1), "t" + t.Number + " dEnergy " + de.ToString("0.##") + " predicted " + pe + " hits: " + string.Join(",", TickHits));
            }
        }
        // heals and shields on any character: Health / Shield rise this tick
        foreach (var g in effects.Where(kv => kv.Value.Kind == KitEffectKind.Heal || kv.Value.Kind == KitEffectKind.Shield).GroupBy(kv => new { kv.Value.Target, kv.Value.Kind }))
        {
            Char c; if (!chars.TryGetValue(g.Key.Target, out c) || double.IsNaN(c.Health)) continue;
            if (!visible(g.Key.Target)) { T.Add("(not visible to the recorder)|" + g.First().Key + " " + g.Key.Kind, true); continue; }
            bool heal = g.Key.Kind == KitEffectKind.Heal;
            double before = heal ? c.Health : c.Shield, after = F(c.E, heal ? "Health" : "Shield", before);
            if (double.IsNaN(before)) continue;
            double want = g.Sum(kv => kv.Value.Amount), rise = after - before;
            var causes = g.Select(kv => kv.Key).Distinct().ToList(); string ck = causes.Count == 1 ? causes[0] : "(mixed)";
            if (heal)
            {
                double maxH = F(c.E, "MaxHealth", double.NaN), recH = F(c.E, "MaxRecoveryHealth", double.NaN); if (!double.IsNaN(recH) && recH > 0 && !double.IsNaN(maxH)) maxH = Math.Min(maxH, recH);
                if (!double.IsNaN(maxH) && before >= maxH - 0.01) { T.Add("(target at full health)|" + ck + " heal", true); continue; }
                double room = double.IsNaN(maxH) ? want : Math.Min(want, maxH - before);
                bool exact = Math.Abs(rise - room) < StatTol;
                // other changes on the same tick (enemy damage, other heals): consistency only
                bool noisy = Math.Abs(F(c.E, "IncomingDamage", 0)) > 0 || rise < room - StatTol;
                if (exact) Check(ck, "heal", true);
                else if (noisy) Check(ck, "heal(other changes this tick)", rise <= room + 30, "t" + t.Number + " health rise " + rise.ToString("0.##") + " predicted +" + want + " on " + g.Key.Target);
                else Check(ck, "heal", false, "t" + t.Number + " health rise " + rise.ToString("0.##") + " predicted +" + want + " on " + g.Key.Target);
            }
            else Check(ck, "shield", Math.Abs(rise - want) < StatTol || (rise < want && rise > 0), "t" + t.Number + " shield rise " + rise.ToString("0.##") + " predicted +" + want + " on " + g.Key.Target);
        }

        // buffs / knockbacks
        var used = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ApplyBuff || x.Value.Kind == KitEffectKind.Knockback))
        {
            var ef = kv.Value; string bname = Name(cat, ef.TypeId);
            if (!visible(ef.Source) || !visible(ef.Target)) { T.Add("(not visible to the recorder)|" + kv.Key + " buff", true); continue; }
            { Char dc; if (chars.TryGetValue(ef.Target, out dc) && F(dc.E, "Health", 1) <= 0) { T.Add("(target killed by the hit)|" + kv.Key + " buff", true); continue; } }
            var m = spawnedBuffs.FirstOrDefault(e => !used.Contains(e) && e.TypeId == ef.TypeId && Ref(e, "Target") == ef.Target);
            Check(kv.Key, (ef.Kind == KitEffectKind.Knockback ? "knockback:" : "buff:") + bname, m != null, "t" + t.Number + " predicted " + bname + " on " + TN(ef.Target) + " live:" + string.Join("/", ctx.BuffsOn(ef.Target).Select(b => Name(cat, b.TypeId))) + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; recorded owned spawns this tick: " + string.Join(",", spawnedBuffs.Select(e => e.TypeName + "->" + Ref(e, "Target"))));
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                var tp = Vec(m, "TargetPosition"); Char tk;
                if (tp.HasValue && chars.TryGetValue(ef.Target, out tk))
                {
                    var p0 = CurrentPos(tk) ?? tk.Pos;
                    double err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount);
                    var spec = SpecFor(live, ef); var inp = Vec(tk.E, "InputDirection") ?? default(Vector2); float ms = (float)F(tk.E, "MovementSpeed", 0);
                    if (spec != null && V2.Len(inp) > 0.5f && KnockbackRules.UseInputInfluence) { var u = V2.Norm(inp); float k = spec.InputOffset(ms, ef.Amount, ef.Duration); err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount + u * k); }
                    Measure(kv.Key + " " + bname + " TargetPosition error (m)", err);
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " " + bname + " err " + err.ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || CastObjects.Contains(e.TypeName)) continue;
            if (TypeRef(e, "AbilityType") == 0 && (e.TypeName.StartsWith("ArenaEquipment") || e.TypeName == "Haste" || e.TypeName == "Slow")) { T.Add("(equipment buff, no AbilityType)|" + e.TypeName, true); continue; }
            if (e.TypeName == "Swarm" && TypeRef(e, "AbilityType") == SwarmAbility) { T.Add("recall:Swarm(cast: SwarmSingleTarget is not networked)|explained", true); continue; }
            int ab = TypeRef(e, "AbilityType"); RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            Check("recall:" + e.TypeName, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn);
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);

        // spawns
        var usedS = new HashSet<EntityState>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Spawn))
        {
            var ef = kv.Value; string sname = Name(cat, ef.TypeId);
            var cands = spawnedOwned.Where(e => !usedS.Contains(e) && e.TypeId == ef.TypeId).ToList();
            // scatter moths: match by direction toward the target
            EntityState m = null;
            if (cands.Count > 0)
            {
                Func<EntityState, double> score = e =>
                {
                    var p = Vec(e, "StartPosition") ?? Vec(e, "Position") ?? Vec(e, "SpawnPosition"); var dir = Vec(e, "Direction");
                    double s = p.HasValue ? V2.Dist(p.Value, ef.Position) : 0;
                    if (dir.HasValue && V2.Len(ef.Direction) > 1e-3f) s += 1 - V2.Dot(V2.Norm(dir.Value), V2.Norm(ef.Direction));
                    return s;
                };
                m = cands.OrderBy(score).First();
            }
            Check(kv.Key, "spawn:" + sname, m != null, "t" + t.Number + " predicted " + sname + " at " + ef.Position + (ef.Note != null ? " (" + ef.Note + ")" : "") + "; owned spawns this tick: " + string.Join(",", spawnedOwned.Select(e => e.TypeName)));
            if (m == null) continue;
            usedS.Add(m);
            var mp = Vec(m, "TargetPosition") ?? Vec(m, "Position") ?? Vec(m, "StartPosition");
            var rp = Vec(m, "StartPosition") ?? Vec(m, "Position") ?? Vec(m, "SpawnPosition");
            if (sname == "ArachnophobiaLesser") { var tp = Vec(m, "TargetPosition"); if (tp.HasValue) { var predTp = ef.Payload != null && ef.Payload.Has("TargetPosition") ? ef.Payload.Vec("TargetPosition") : ef.Direction; double err = V2.Dist(tp.Value, predTp); Measure("ArachnophobiaLesser TargetPosition error (m)", err); Check(kv.Key, "spawn:ArachnophobiaLesser target within 0.1", err <= 0.1, "t" + t.Number + " err " + err.ToString("0.00")); } }
            else if (rp.HasValue && sname != "InfestSecond") { double err = V2.Dist(rp.Value, ef.Position); Measure(kv.Key + " " + sname + " position error (m)", err); Check(kv.Key, "spawn:" + sname + " position within 0.35", err <= 0.35, "t" + t.Number + " err " + err.ToString("0.00")); }
        }
        foreach (var e in spawnedOwned)
        {
            if (!SpawnRecall.Contains(e.TypeName)) continue;
            Check("recall:" + e.TypeName, "explained", usedS.Contains(e), "t" + t.Number + " " + e.TypeName + " ability " + Name(cat, TypeRef(e, "AbilityType")));
        }
    }

    static readonly Dictionary<EntityId, string> CharType = new Dictionary<EntityId, string>();
    static readonly List<string> TickHits = new List<string>();
    static bool UseAmplify = true;
    static double Amplify(Ctx ctx, RetailCatalog cat, EntityId target, EntityId cause)
    {
        double f = 1; foreach (var b in ctx.BuffsOn(target)) { if (b.Id == cause) continue; RetailType bt; if (cat.TryGet(b.TypeId, out bt) && bt.HasConst("AmplifyFactor") && bt.Is("Buff")) f += bt.Single("AmplifyFactor"); }
        return f;
    }
    static bool IsDummy(EntityId id) { string s; return CharType.TryGetValue(id, out s) && s.StartsWith("ArenaDummy/"); }
    static string TN(EntityId id) { string s; return id + (CharType.TryGetValue(id, out s) ? "(" + s + ")" : ""); }
    static readonly Dictionary<EntityId, double> EnergyPrev = new Dictionary<EntityId, double>();
    static readonly Dictionary<EntityId, List<KeyValuePair<string, KitEffect>>> EnergyPending = new Dictionary<EntityId, List<KeyValuePair<string, KitEffect>>>();

    static KnockbackSpec SpecFor(Dictionary<EntityState, Live> live, KitEffect ef)
    {
        RetailType src = null;
        foreach (var l in live.Values) if (l.O != null && l.O.Id == ef.Cause) { src = l.O.Type; break; }
        if (src == null) LastCauseType.TryGetValue(ef.Cause, out src);
        if (src == null) return null;
        var b = KnockbackRules.For(src); return b != null && b.Type != null && b.Type.Id == ef.TypeId ? b : null;
    }

    /// <summary>Damage / Health / Shield stats arrive at 0.1 precision.</summary>
    const double StatTol = 0.101;
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"MothProjectile","Projectile","script","flight = Projectile; enemy: Damage 10 + EnergyGain 5 + MothDebuff (replaces the live one); ally (own Queen included): Healing 7 + MothBuff + EnergyGain scaled by the healing done (room = min(MaxHealth, MaxRecoveryHealth) - Health); owner SelfHealing 3; rite objects take damage but no debuff; ArenaDummy: energy yes, Damage stat no","MothProjectile"},
        new[]{"LesserMothProjectile","Projectile","script","HeartOfTheSwarm scatter moth (spawned when a Swarm shield breaks): same script, Damage 5 / Healing 3 / SelfHealing 1, EnergyGain 0","LesserMothProjectile;recall:LesserMothProjectile"},
        new[]{"MothDebuff","Effects","script","Ticks 3 over 6 s (not on impact): Drain 6 is the total, 2 per tick (Pestilus Damage stat); amplified by the target's AmplifyFactor buffs","MothDebuff;recall:MothDebuff"},
        new[]{"MothBuff","Effects","script","Ticks 3 over 6 s: Healing 6 total, 2 per tick","MothBuff;recall:MothBuff"},
        new[]{"Arachnophobia","Strikes","script","Throw arc (TimeUntilHit 0.9); landing on the removal tick (post-move poses): Radius 1.725 + target radius, enemies Panic DebuffDuration 1.5 (+0.5 SpiderlingVenom), venom Damage 8, EnergyGain 5 each; EggCarrier spawns ArachnophobiaLesser to TP + 0.75 x (TP - SP)","Arachnophobia"},
        new[]{"ArachnophobiaLesser","Strikes","script","EggCarrier egg (TimeUntilHit 1, Radius 1.8): same landing script","ArachnophobiaLesser;recall:ArachnophobiaLesser"},
        new[]{"Panic","Effects","exception","engine fear (DebuffType 401866666; HasteFactor/DamageBreak/ApplicationForce from the applier's constants); applied by the Arachnophobia and Queen scripts","recall:Panic"},
        new[]{"QueenThrow","Strikes","script","instant throw (TimeUntilHit 0); removal tick: spawn Queen (CreateObject) at TargetPosition","QueenThrow"},
        new[]{"Queen","Effects","script","Living summon (MaxHealth 30, Duration 5, Ticks 8): SwarmQueen Swarm 1.2 s on spawn; every tick heals allies within Radius 2.5 by Healing/TickCount = 2 (enemies take nothing); natural expiry (LastTick, not when killed): enemies in Radius take AreaDamage 16 and Panic PanicDuration 0.6 (+0.6 BroodmotherNew)","Queen;recall:Queen"},
        new[]{"Swarm","Effects","script","shield ShieldAmount 28 on the holder (SwarmSingleTarget 2.5 s; SwarmQueen 1.2 s on the Queen); only when the shield breaks (payload -194620140) and with HeartOfTheSwarm: one LesserMothProjectile per character within ScatterRadius 7, from holder + dir x 1 (SpawnOffset)","Swarm;recall:Swarm"},
        new[]{"Infest","Movement","script","TravelBuff dash (Movement); contact = early end: InfestingBuff + RecastBuff on Pestilus, ally InfestAllyBuff + Healing 8, enemy InfestEnemyDebuff; all four Duration 2 (+0.5 DefilerNew)","Infest"},
        new[]{"InfestingBuff","Effects","script","Pestilus inside the host; end (recast or Duration): InfestSecond exit dash","InfestingBuff;recall:InfestingBuff;recall:InfestSecond"},
        new[]{"InfestEnemyDebuff","Effects","script","AmplifyFactor 0.25 (damage taken x1.25, host Effects fold); DefilerNew: Damage 10 over 5 ticks on the type Duration 2 (TickOnImpact, first at spawn+1); its own ticks are not amplified","InfestEnemyDebuff;recall:InfestEnemyDebuff"},
        new[]{"InfestAllyBuff","Effects","script","FortifyFactor 0.75; DefilerNew: Healing 10 over 5 ticks","InfestAllyBuff;recall:InfestAllyBuff"},
        new[]{"RecastBuff","Cast","exception","InfestRecast slot (RecastBuff 2103673506): applied by the Infest script; the recast itself is the cast pipeline","recall:RecastBuff"},
        new[]{"Bloodsucker","Projectile","script","flight = Projectile; enemy: Damage 30 + EnergyGain 10 + knockback 0.8/0.2 (KnockbackRules); ally: Healing 30","Bloodsucker"},
        new[]{"ScarabProjectile","Projectile","script","flight = Projectile; enemy: Damage 26 + knockback 0.8/0.2 + ScarabDebuff; ally: Healing 26 + ScarabBuff","ScarabProjectile"},
        new[]{"ScarabDebuff","Effects","script","Ticks 4 / 4 s: Damage 24 total (6 per tick)","ScarabDebuff;recall:ScarabDebuff"},
        new[]{"ScarabBuff","Effects","script","Ticks 4 / 4 s: Healing 24 total","ScarabBuff;recall:ScarabBuff"},
        new[]{"Knockback","Movement","generic","KnockbackRules (type 39) from Bloodsucker / ScarabProjectile constants","recall:Knockback"},
    };
    static readonly string[][] RiteTable = {
        new[]{"SpiderlingVenomUpgrade","script","ArachnophobiaScript: +BonusPanicDuration 0.5 and Damage 8 per enemy","equipped (29 character entities)"},
        new[]{"EggCarrierUpgrade","script","ArachnophobiaScript: main egg spawns ArachnophobiaLesser (EggCarrierDistance 0.75); the ability swap to ArachnophobiaEggCarrierAbility is the Rites engine","equipped (29)"},
        new[]{"SwarmQueenUpgrade","script","QueenScript: Swarm (ShieldDuration 1.2) + 28 shield on the Queen at spawn","equipped (29)"},
        new[]{"BroodmotherNewUpgrade","script","QueenScript: Queen expiry Panic +BonusDuration 0.6 (CooldownReduction: cast pipeline)","equipped (26)"},
        new[]{"HeartOfTheSwarmUpgrade","script","SwarmScript: a broken Swarm scatters LesserMothProjectile (CooldownReduction 3 on Swarm: Rites engine)","equipped (24)"},
        new[]{"DefilerNewUpgrade","script","InfestScript: +BonusDuration 0.5 on InfestingBuff/RecastBuff/ally/enemy buffs; InfestTicksScript Damage/Healing 10 over 5 ticks","equipped (5)"},
        new[]{"HiveMindUpgrade","exception","BonusMovementSpeed 0.4 for the commanded Queen (QueenCommand motion is not a kit script)","equipped (3), not scored"},
        new[]{"OverlordUpgrade","exception","Moth: OverlordBuff haste stacks (HarvestFactor 0.06, MaxStacks 3); not scripted","no v409 evidence"},
        new[]{"BloodLeecherUpgrade","exception","Bloodsucker variant (no own constants)","no v409 evidence"},
        new[]{"ColonyUpgrade","exception","Bloodsucker scatter (ScatterProjectile at characters within 7 m); not scripted","no v409 evidence"},
        new[]{"InsectivoreUpgrade","exception","Bloodsucker +InsectivoreDamage/Healing vs Moth buff holders; not scripted","no v409 evidence"},
        new[]{"SporesUpgrade","exception","Infest empower/weaken factors (Effects fold); not scripted","no v409 evidence"},
        new[]{"ScourgeUpgrade","exception","Infest SwarmingMaxHits 2; not scripted","no v409 evidence"},
        new[]{"SacrificeUpgrade","exception","Queen sacrifice pulse slow + BonusDamage; not scripted","no v409 evidence"},
        new[]{"LordOfTheFliesNewUpgrade","script","ScarabScript: +BonusDamage/BonusHealing 4 (blind curve not scripted)","no v409 evidence"},
        new[]{"DisperseUpgrade","exception","Infest exit knockback 3.75/0.5 + snare; not scripted","no v409 evidence"},
        new[]{"ProliferateUpgrade","exception","Bloodsucker BonusRange 0.1 (Rites engine constant)","no v409 evidence"},
    };
    static readonly List<string> Findings = new List<string> {
        "Pestilus's retail folder is Characters\\BloodPriest (champion type BloodPriest 1649551456). No v410 recording has one; the 8 installed v409 recordings do (29 BloodPriest entities over the rounds; 3,501 releases: Moth Command 2,527, Arachnophobia 244, Queen 217, Infest 182, Hive Mind (QueenCommand) 147, Swarm 118, Scarab 33, Bloodsucker 20, Scarab Pack 12). Decoded with dataserver/data/v409 (NetworkSchema.LoadClient(data/v409, GameplayVersion 409)); constants from the v410 catalog (no BloodPriest constant changed 409->410). Old\\409\\ClientReplays has no BloodPriest.",
        "Networked objects owned by a BloodPriest: MothProjectile 2,433, MothBuff 1,068, MothDebuff 438, Swarm 335, Arachnophobia 249, ArachnophobiaLesser 247, Queen 218, QueenThrow 218, QueenRecastBuff 220, LesserMothProjectile 138, Panic 136, Infest 119, InfestSecond 72, InfestingBuff 72, RecastBuff 72, InfestAllyBuff 37, InfestEnemyDebuff 35, ScarabProjectile 33, Knockback 25, Bloodsucker 20, ScarabDebuff 17, ScarabPackBuff 12. Never on the wire: QueenCommand, BrainBugCommand, InfestRecast, SwarmSingleTarget, ShieldScatterProjectile, ScatterProjectile, Vomit, BrainBugProjectile (no EX Bloodsucker / EX Arachnophobia releases in v409).",
        "Moth Command: enemy hit Damage 10 + EnergyGain 5 + MothDebuff (a new one replaces the live one, payload 236468642); ally hit Healing 7 + MothBuff and EnergyGain 5 scaled by the healing actually done (heal room = min(MaxHealth, MaxRecoveryHealth) - Health; overheal gives no energy; unscaled 94.27%); the owner heals SelfHealing 3 on every hit. Moths heal and buff Pestilus's own Queen (ignoring the Queen: 95.1%). Rite objects (RiteOfEarthObject, team 0) take the damage but get no debuff. Hits on an ArenaDummy grant energy but do not raise Pestilus's Damage stat. Energy is synced as whole numbers (fractional predictions within 1 pass).",
        "MothDebuff Drain 6 / MothBuff Healing 6 are totals over TickCount 3 (2 per tick every 2 s, not on impact; 6 per tick: 92.45%). Damage taken is amplified by the target's live AmplifyFactor buffs (InfestEnemyDebuff 0.25: 2.5 per tick), except the amplifying debuff's own ticks.",
        "Arachnophobia lands on its removal tick (TimeUntilHit 0.9; lesser egg 1.0): enemies within Radius + their SpellCollisionRadius get Panic (DebuffDuration 1.5 + SpiderlingVenom 0.5 = 2.0 recorded) and venom Damage 8, EnergyGain 5 each. EggCarrier: ArachnophobiaLesser spawns on the same tick from the landing point to TP + 0.75 x (TP - SP) (246/247; target error median 0.012 m; 18 larger errors look like clamped arcs).",
        "Queen: QueenThrow (TimeUntilHit 0) is removed one tick after its spawn and the Queen appears on that tick at TargetPosition (216/218, position error 0). SwarmQueen puts a 1.2 s Swarm (28 shield) on it. Each of its 8 ticks (Duration 5) heals allies within Radius 2.5 by Healing / TickCount = 2; enemies take no pulse damage. On natural expiry (removal payload LastTick, not when killed: KillerId) enemies within Radius take AreaDamage 16 and Panic 0.6 s + BroodmotherNew 0.6 = 1.2 s.",
        "Swarm (SwarmSingleTarget is not networked; the Swarm buff is the cast result): ShieldAmount 28 for Duration 2.5. Only when the shield is broken (removal payload -194620140) and the owner has HeartOfTheSwarm, one LesserMothProjectile is spawned per character within ScatterRadius 7, starting 1 m (SpawnOffset) from the holder toward it (expiry gives no moths; scatter on expiry too: 91.69%). Without the rite no ShieldScatterProjectile appears on the wire.",
        "Infest: the dash ends early on contact; InfestingBuff + RecastBuff (InfestRecast) on Pestilus, InfestAllyBuff + Healing 8 on an ally or InfestEnemyDebuff on an enemy, on the removal tick (occasionally InfestingBuff one tick after the ally buff). DefilerNew adds BonusDuration 0.5 to all four and Damage/Healing 10 over 5 ticks that run on the type Duration 2 (first tick at spawn+1). InfestingBuff's end (recast or Duration) spawns InfestSecond on the same tick (72/72).",
        "Bloodsucker: Damage 30 + EnergyGain 10 + Knockback 0.8 m / 0.2 s along the projectile direction (TargetPosition error median 0.088 m with KnockbackRules input influence). Scarab: Damage 26 + knockback 0.8/0.2 + ScarabDebuff (24 over 4 ticks = 6 per tick, 51/51); ally Healing 26 + ScarabBuff.",
        "Owned buffs without AbilityType (Haste 2 s on Pestilus + Slow 0.2 on the hit enemy, ArenaEquipment*) are Arena equipment effects, not kit objects; counted under '(equipment buff, no AbilityType)'.",
        "Residuals: Projectile component flights (MothProjectile hit 1363/1479, rangeEnd 761/810: misses against moving/dashing targets; the component belongs to the projectile gate); Swarm scatter count (128/150: some characters in range get no moth); Queen expiry Panic 19/25; Infest contact detection (63/64 predicted, 12 InfestAllyBuff spawns not explained: contact geometry, slack 0.6 m); 38 MothDebuff tick damage mismatches on targets that died, left sight or had other damage modifiers.",
        "Measured switches (kit table rate with the alternative): MothTickAmountPerTick=1 92.45, MothAllyEnergyScaled=0 94.27, MothIgnoresOwnQueen=1 95.1, SwarmScatterOnlyWhenBroken=0 91.69, QueenBurstOnlyOnExpiry=0 96.05, NoBuffsOnRiteObjects=0 95.99; defaults 96.47.",
    };
    static readonly List<string> LibraryRequests = new List<string> {
        "Effects/DamageResolver: damage taken x (1 + sum AmplifyFactor of the target's live buffs), excluding the amplifying buff's own ticks (InfestEnemyDebuff 0.25; Bloodsucker BuffType2 Amplify). The gate emulates it host-side; kits do not multiply.",
        "Effects/energy: EnergyGain on ally heals scales with the healing actually done (room = min(MaxHealth, MaxRecoveryHealth) - Health). The Pestilus kit computes it via ctx.TryCharacter; a shared helper (KitApi or Effects) would serve every healer kit.",
        "Score/Vitals: hits on ArenaDummy grant energy but do not raise the attacker's Damage stat; rite objects (RiteOf*) take damage but receive no buffs. Worth a shared rule in Vitals/Effects instead of per-kit checks.",
        "Host (HOST-CONTRACT.md): map the retail removal payload -194620140 (shield depleted) to KitRemoveReason.Broken; Swarm scatters only on Broken.",
        "Strikes/Throw: QueenThrow (TimeUntilHit 0) creates its CreateObject on the throw's removal tick at TargetPosition; the Throw component could create it so no kit script is needed.",
        "Movement/TravelBuff: Infest contact (MaxHits 1, Radius 0.6, CollisionFrontOffset 0.1) ends the travel early; a Displacement contact event for TravelBuffs with MaxHits would replace the kit's nearest-character test at removal.",
        "Net/replay tooling: kit gates on v409 evidence need NetworkSchema.LoadClient(dataserver/data/v409, GameplayVersion 409) for both ReplayReader and ReplayWorld; a shared replay-set helper (v409 + v410 files by champion) would avoid each gate re-implementing it.",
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
            string status = n == 0 ? (row[2] == "script" ? "scripted, no v409 checks" : row[2] + ", no v409 checks") : 100.0 * p2 / n >= 95 ? row[2] == "script" ? "scripted, gated" : row[2] + ", gated" : row[2] == "script" ? "scripted, partial" : row[2] + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(22) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        foreach (var kv in T.C.Where(kv => kv.Key.StartsWith("("))) Out.WriteLine("   " + kv.Key + " " + kv.Value[1] + "/" + kv.Value[0]);
        var listed = new HashSet<string>(KitTable.Select(r => r[0]).Concat(RiteTable.Select(r => r[0])));
        var others = cat.Types.Where(x => x.Path != null && x.Path.StartsWith(PestilusData.Folder, StringComparison.Ordinal) && !listed.Contains(x.Name)).OrderBy(x => x.Name)
            .Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "BloodPriest" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : x.Is("Upgrade") ? "rite (see riteTable)" : "unclassified" } }).ToList();
        var rites = RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] }, { "evidence", r[3] } }).ToList();
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = PestilusKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(PestilusKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var report = new Dictionary<string, object> {
            { "scope", "Pestilus kit scripts (dataserver/Kits/Pestilus; retail folder Characters\\BloodPriest) replay-seeded against the 8 installed v409 recordings with a BloodPriest (decoded with dataserver/data/v409; no v410 recording has Pestilus). Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; projectile hits use the recorded removal Target." },
            { "summary", new Dictionary<string, object> { { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table }, { "riteTable", rites }, { "otherObjects", others }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes; '(target at full health)' heals had no room. recall:* rows count recorded Pestilus-owned spawns explained by a prediction on the same tick." } };
        Out.WriteLine("kit table " + tp + "/" + tn + " (" + Rate(tp, tn) + "%), all attributed " + allP + "/" + allN + " (" + Rate(allP, allN) + "%)");
        if (outPath != "-")
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            File.WriteAllText(outPath, Pretty(js.Serialize(report)) + "\n", new UTF8Encoding(false));
            Out.WriteLine("wrote " + outPath);
        }
        foreach (var kv in Dist) Out.WriteLine("dist " + kv.Key + ": " + ((Dictionary<string, object>)dist[kv.Key])["median"] + " median, p90 " + ((Dictionary<string, object>)dist[kv.Key])["p90"] + " n=" + kv.Value.Count);
        foreach (var kv in Fails) { Out.WriteLine("FAIL " + kv.Key); foreach (var s in kv.Value.Take(5)) Out.WriteLine("    " + s); }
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

/// <summary>Entry point: installs the retail assembly resolver before any type that references game assemblies is touched.</summary>
static class PestilusGateMain
{
    static int Main(string[] args)
    {
        string root = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        DataHost.RetailPaths.GameRoot = root; DataHost.RetailBoot.Install();
        return Run(args, root);
    }
    static int Run(string[] args, string root) { return PestilusGate.Entry(args, root); }
}
