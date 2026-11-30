// JadeGate.exe [gameRoot] [out.json|-] [--replays a,b] [--max N] [--variant name=value ...] [--data <v409 dir>]
// Replay-seeded gate for the Jade kit scripts (Kits/Jade/JadeKit.cs; retail folder Characters\Gunner, champion type Gunner 65687534).
// Jade has no v410 recording: the gate runs on the v409 recordings (header GameplayVersion 409, installed ClientReplays plus the extra
// Old\409\ClientReplays copies) decoded with the v409 schema in dataserver/data/v409 (NetworkStructure.bin + Gameplay.go.bin). v409 and
// v410 differ only in SharedSeason* types (outputs/Data host - v409 round trip.json), so constants come from the v410 RetailCatalog.
// The gate is the host: it mirrors the recorded world tick by tick, creates a KitObject for every Jade-owned object a script drives
// (state seeded from the synced spawn fields), calls OnSpawn / OnTick / OnHit / OnMoved / OnRemoved like MatchSim would, and compares the
// emitted KitEffects with what the original server did on the same tick:
//   damage   : sum of predicted Damage by Jade vs her Damage stat rise (dummy targets: dummy Health drop)
//   energy   : predicted EnergyGain vs her Energy rise (ticks where Energy fell = EX / ultimate spend are skipped)
//   buffs    : predicted ApplyBuff (target, type) vs recorded Jade-owned buff spawns on that target this tick (+ Duration)
//   knockback: predicted Knockback vs recorded spawn (type, Duration exact, TargetPosition distance)
//   shield   : predicted Shield grant vs the target's Shield rise
//   spawn    : predicted Spawn (Explosive Shells) vs recorded Jade-owned spawn of that type this tick
//   consume  : predicted RemoveBuff vs recorded removal of that buff on the target this tick
//   recall   : recorded Jade-owned kit buff spawns / shell spawns explained by a prediction on the same tick
//   flight   : Projectile component (replay seed) removal tick/kind/target vs recorded; pierce lists vs the synced Targets list
// Hit inputs (the host's component events): consumed projectiles = recorded removal Target; piercing projectiles (Snipe, SnapShot,
// DisablingShot, JunkShot) = new entries of the synced Targets list (the Projectile component's pierce list is scored separately).
// Report: outputs/Data host - Jade kit gate.json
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
using DataHost.Kits.Jade;
using DataHost.Movement;
using DataHost.Strikes;
using Gameplay;
using MathCore;

static class JadeGate
{
    static TextWriter Out;
    static readonly Regex IdRx = new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"), VecRx = new Regex(@"X:\s*(-?[\d.E+-]+)\s*Y:\s*(-?[\d.E+-]+)"), NumRx = new Regex(@"-?\d+");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const int WallPayload = -659385717, ReplacedPayload = 236468642, RangeEndPayload = -1913042087, ProjWallPayload = -6723727;
    const string Champion = "Gunner";
    const int ChampionId = 65687534;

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
        var main = Directory.GetFiles(RetailPaths.Replays, "*.clientreplay").OrderBy(f => f).ToList();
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
        string[] filter = null; int max = 0; string dataDir = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--replays") filter = args[i + 1].Split(',');
            if (args[i] == "--max") max = int.Parse(args[i + 1]);
            if (args[i] == "--data") dataDir = args[i + 1];
            if (args[i] == "--variant") SetVariant(args[i + 1]);
        }
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        var opts = new HashSet<string> { "--replays", "--variant", "--max", "--data" };
        var pos = args.Where((a, i) => !a.StartsWith("--") && !(i > 0 && opts.Contains(args[i - 1]))).ToList();
        string outPath = pos.Count > 1 && pos[1] != "-" ? pos[1] : Path.Combine(repo, "outputs", "Data host - Jade kit gate.json");
        if (dataDir == null) dataDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
        NetworkSchema schema = null;
        for (int attempt = 0; schema == null; attempt++)
        {
            try { schema = NetworkSchema.Load(Path.Combine(dataDir, "NetworkStructure.bin"), Path.Combine(dataDir, "Gameplay.go.bin"), new NetworkSchemaOptions { GameplayVersion = 409 }); }
            catch (IOException ex) { if (attempt > 20) throw; Out.WriteLine("v409 schema busy (" + ex.Message + "), retrying"); System.Threading.Thread.Sleep(3000); }
        }
        CharsNow = null;
        JadeKit.CastingAbility = (c, id) => { Char ch; if (CharsNow == null || !CharsNow.TryGetValue(id, out ch)) return 0; return UsePrevCasting ? ch.CastingPrev : TypeRef(ch.E, "CastingAbilityType"); };

        var cat = RetailCatalog.Load(root);
        ProjectileRules.InstallDefaults(cat); StrikeRules.InstallDefaults(cat);
        JadeKit.Install(cat);
        var D = JadeKit.Data;
        var kitTypes = new HashSet<int>(cat.Types.Where(t => t.Path != null && t.Path.StartsWith(JadeData.Folder, StringComparison.Ordinal)).Select(t => t.Id));
        var kitAbilities = new HashSet<int>(cat.Types.Where(t => kitTypes.Contains(t.Id) && t.Is("Ability")).Select(t => t.Id));
        var replayInfo = new List<object>();
        var files = FindReplays(root, Path.Combine(root, @"Old\409\ClientReplays"), filter, max);
        Out.WriteLine("v409 recordings with a Gunner: " + files.Count);

        foreach (var file in files)
        {
            var hdr = ReplayReader.ReadHeader(file); Rec = Path.GetFileNameWithoutExtension(file);
            MapGeometry map = null;
            try { map = new MapGeometry(root, hdr.Map ?? "37bc7bd5353c26b4e93cb844b3c67c12"); map.SetCollision(MapGeometry.SpawnBlock, false); } catch (Exception ex) { Out.WriteLine("map " + hdr.Map + ": " + ex.Message); }
            var msByTick = new List<KeyValuePair<int, int>>();
            foreach (var env in new ReplayReader(file, schema).Envelopes()) msByTick.Add(new KeyValuePair<int, int>(env.Tick, env.Ms));
            var frame = new Dictionary<int, int>(); for (int i = 0; i + 1 < msByTick.Count; i++) frame[msByTick[i].Key] = msByTick[i + 1].Value - msByTick[i].Value;

            var w = new ReplayWorld(file, schema);
            var chars = new Dictionary<EntityId, Char>(); var jade = new HashSet<EntityId>();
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
                            if (e.TypeName == Champion) jade.Add(c.Id);
                        }
                    foreach (var r in t.Removed) if (r.Final != null) chars.Remove(new EntityId(r.Record.Index, r.Record.Generation));
                    ctx.Views.Clear();
                    foreach (var c in chars.Values)
                        ctx.Views.Add(new CharacterView { Id = c.Id, TypeId = c.E.TypeId, Team = c.Team, Position = c.HasPos ? c.Pos : new Vector2(1e4f, 1e4f), SpellCollisionRadius = c.Radius, IsDead = c.Dead, IsUnHitable = c.UnHitable });
                    if (jade.Count == 0) { Advance(chars, t); continue; }
                    foreach (var e in t.Spawned.Concat(t.Updated))
                        if (e.TypeName == "BattleriteStateSystem")
                        {
                            var o = Ref(e, "Owner"); if (o == null || !jade.Contains(o.Value)) continue;
                            var items = e.GetItems("EquippedBattlerites"); if (items == null) continue;
                            var s = new HashSet<int>(); foreach (var it in items) { var m = NumRx.Match(it.ToString()); if (m.Success) s.Add(int.Parse(m.Value)); }
                            if (s.Count > 0) rites[o.Value] = s;
                        }
                    foreach (var f in jade) { Char fc; if (chars.TryGetValue(f, out fc) && fc.Aim.HasValue) ctx.Aim[f] = fc.Aim.Value; }

                    // --- observations this tick
                    var spawnedOwned = new List<EntityState>(); var spawnedBuffs = new List<EntityState>();
                    foreach (var e in t.Spawned)
                    {
                        var o = Ref(e, "Owner") ?? Ref(e, "OriginalOwner");
                        if (o == null) continue;
                        EntityId champ;
                        if (jade.Contains(o.Value)) champ = o.Value; else if (!owned.TryGetValue(o.Value, out champ)) continue;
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
                        if (s != null && !kitTypes.Contains(e.TypeId)) s = null;   // other kits' scripts on shared types are not Jade's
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
                    // 5. compare
                    Compare(ctx, t, jade, chars, spawnedOwned, spawnedBuffs, removedBy, owned, cat, D, live, kitTypes, kitAbilities, wallRule);
                    // 6. mirrors
                    foreach (var r in t.Removed)
                    {
                        if (r.Final == null) continue; KitBuffView bv;
                        if (buffEnt.TryGetValue(r.Final, out bv)) { buffEnt.Remove(r.Final); List<KitBuffView> lst; if (buffs.TryGetValue(bv.Target, out lst)) lst.RemoveAll(x => x.Id == bv.Id); }
                    }
                    foreach (var e in t.Spawned)
                    {
                        var tg = Ref(e, "Target"); if (tg == null || !e.Has("Stacks")) continue;
                        var bv = new KitBuffView { Id = Id(e), Owner = Ref(e, "Owner") ?? default(EntityId), Target = tg.Value, TypeId = e.TypeId, CreateMillis = t.Ms, Duration = (float)F(e, "Duration", 0), Stacks = (int)F(e, "Stacks", 1) };
                        buffEnt[e] = bv; List<KitBuffView> lst; if (!buffs.TryGetValue(tg.Value, out lst)) buffs[tg.Value] = lst = new List<KitBuffView>(); lst.Add(bv);
                    }
                    Advance(chars, t);
                }
            }
            catch (Exception ex) { Out.WriteLine(Rec + ": replay aborted: " + ex.GetBaseException().Message); }
            Out.WriteLine(Rec + ": Gunner " + string.Join(",", jade) + " ticks " + ticks + " scripted objects " + objects);
            if (jade.Count > 0)
                replayInfo.Add(new Dictionary<string, object> { { "recording", Path.GetFileName(file) }, { "set", file.IndexOf(@"Old\409", StringComparison.OrdinalIgnoreCase) >= 0 ? "Old\\409 extra" : "installed" }, { "map", hdr.Map }, { "matchType", hdr.MatchType },
                    { "gunner", jade.Select(x => x.ToString()).ToList() }, { "ticks", ticks }, { "scriptedObjects", objects },
                    { "rites", rites.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value.Select(x => { RetailType rt; return cat.TryGet(x, out rt) ? rt.Name : x.ToString(); }).ToList()) } });
        }
        WriteReport(outPath, replayInfo, cat, files.Count);
        return 0;
    }

    static void SetVariant(string kv)
    {
        var p = kv.Split('=');
        if (p[0] == "UsePrevCasting") { UsePrevCasting = p.Length < 2 || p[1] == "1"; return; }
        var f = typeof(JadeKit.Measured).GetField(p[0]);
        if (f == null) { Out.WriteLine("unknown variant " + p[0]); return; }
        if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(p[1], Inv));
        else if (f.FieldType == typeof(int)) f.SetValue(null, int.Parse(p[1], Inv));
        else f.SetValue(null, p.Length < 2 || p[1] == "1" || p[1].Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    static readonly Dictionary<EntityId, RetailType> LastCauseType = new Dictionary<EntityId, RetailType>();
    static Dictionary<EntityId, Char> CharsNow; static bool UsePrevCasting = true;
    static bool Research = Environment.GetEnvironmentVariable("JADE_RESEARCH") == "1";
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
    static readonly HashSet<string> NotKitSpawns = new HashSet<string>(StringComparer.Ordinal) { "BlastVault", "ExtendedBlastVault", "ExplosiveShellsChannel", "RevolverShotRecharge", "SmokeBomb",
        "MountBuff", "SpawnSummonBuff", "HideCharacterBuff", "RoundFinishedCC", "Galopp", "EffectEventSpell", "LinkEffectEventSpell" };

    static void Compare(Ctx ctx, ReplayTick t, HashSet<EntityId> jade, Dictionary<EntityId, Char> chars, List<EntityState> spawnedOwned, List<EntityState> spawnedBuffs,
        Dictionary<EntityState, RemovedEntity> removedBy, Dictionary<EntityId, EntityId> owned, RetailCatalog cat, JadeData D, Dictionary<EntityState, Live> live,
        HashSet<int> kitTypes, HashSet<int> kitAbilities, Dictionary<EntityState, KitEffect> wallRule)
    {
        string cause = "?"; var effects = new List<KeyValuePair<string, KitEffect>>();
        foreach (var e in ctx.Effects) { if ((int)e.Kind == -1) { cause = e.Note; continue; } effects.Add(new KeyValuePair<string, KitEffect>(cause, e)); }

        foreach (var a in jade)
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
            if (ef.Note != null && ef.Note.StartsWith("Silence (target casting ")) { int ca; int.TryParse(ef.Note.Substring(24).TrimEnd(')'), out ca); T.Add("(research) silence when casting|" + Name(cat, ca), m != null); }
            if (m == null) continue;
            used.Add(m);
            if (ef.Duration > 0) Check(kv.Key, "duration:" + bname, Math.Abs(F(m, "Duration", -1) - ef.Duration) < 0.006, "t" + t.Number + " recorded " + F(m, "Duration", -1) + " predicted " + ef.Duration);
            if (ef.Kind == KitEffectKind.ApplyBuff && ef.Note == "Slow" && m.Has("SlowFactor")) Check(kv.Key, "slowFactor:" + bname, Math.Abs(F(m, "SlowFactor", -1) - ef.Amount) < 0.006, "t" + t.Number + " recorded " + F(m, "SlowFactor", -1) + " predicted " + ef.Amount);
            if (ef.Kind == KitEffectKind.Knockback)
            {
                if (ef.Payload != null) wallRule[m] = ef;
                var tp = Vec(m, "TargetPosition"); Char tk;
                if (tp.HasValue && chars.TryGetValue(ef.Target, out tk))
                {
                    var p0 = CurrentPos(tk);
                    double recDist = V2.Dist(tp.Value, p0);
                    double err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount);
                    var inp = Vec(tk.E, "InputDirection") ?? default(Vector2); float ms = (float)F(tk.E, "MovementSpeed", 0);
                    RetailType src; LastCauseType.TryGetValue(ef.Cause, out src);
                    var spec = src != null ? KnockbackRules.For(src) : null;
                    RetailType kbt; bool influence = spec != null && spec.MoveFactor != 0 && !(cat.TryGet(ef.TypeId, out kbt) && kbt.HasConst("AllowMovementInfluence") && !kbt.Bool("AllowMovementInfluence"));
                    if (influence && V2.Len(inp) > 0.5f && KnockbackRules.UseInputInfluence)
                    {
                        var u = V2.Norm(inp); var sp2 = new KnockbackSpec { CanCastAbilities = spec.CanCastAbilities, Influence = spec.Influence };
                        float k = sp2.InputOffset(ms, ef.Amount, ef.Duration); err = V2.Dist(tp.Value, p0 + ef.Direction * ef.Amount + u * k);
                    }
                    Measure(kv.Key + " " + bname + " TargetPosition error (m)", err);
                    if (kv.Key == "JunkShot")
                    {
                        // research: recorded distance vs the travelled distance of the pellet
                        Live jl = live.Values.FirstOrDefault(x => x.O != null && x.O.Id == ef.Cause);
                        Measure("JunkShot knockback |TP-P0| (m)", recDist);
                        Measure("JunkShot knockback predicted distance (m)", ef.Amount);
                        Measure("JunkShot knockback |TP-P0| - predicted (m)", recDist - ef.Amount);
                        if (Research)
                        {
                            int pellets = 0; double minTrav = 1e9; Vector2 jp; ctx.TryPosition(ef.Source, out jp);
                            foreach (var x in live.Values) if (x.O != null && x.Type == "JunkShot" && x.O.Owner == ef.Source && x.O.SpawnMillis == (jl != null ? jl.O.SpawnMillis : -1))
                            { if (List(x.E, "Targets").Contains(ef.Target)) pellets++; minTrav = Math.Min(minTrav, V2.Dist(x.O.State.Vec("StartPosition"), tk.Pos)); }
                            var inp2 = Vec(tk.E, "InputDirection") ?? default(Vector2);
                            Out.WriteLine("JUNK " + Rec + " t" + t.Number + " rec " + recDist.ToString("0.000") + " pellets " + pellets + " trav " + minTrav.ToString("0.000") + " jadeDist " + V2.Dist(jp, tk.Pos).ToString("0.000") + " age " + (jl != null ? (t.Ms - jl.O.SpawnMillis) : -1) + " bp " + ctx.HasRite(ef.Source, D.BlackPowderRite) + " input " + V2.Len(inp2).ToString("0.0") + " ms " + F(tk.E, "MovementSpeed", 0).ToString("0.00") + " dirDot " + V2.Dot(V2.Norm(tp.Value - p0), ef.Direction).ToString("0.000"));
                        }
                    }
                    Check(kv.Key, "knockback:targetWithin0.35", err <= 0.35, "t" + t.Number + " " + bname + " err " + err.ToString("0.00") + " |TP-P0| " + recDist.ToString("0.00") + " predicted " + ef.Amount.ToString("0.00"));
                }
            }
        }
        foreach (var e in spawnedBuffs)
        {
            if (used.Contains(e) || NotKitSpawns.Contains(e.TypeName)) continue;
            int ab = TypeRef(e, "AbilityType");
            if (e.TypeName == "Stealth" && ab == D.StealthAbility) continue;   // the cast object itself
            if (!kitTypes.Contains(e.TypeId) && !kitAbilities.Contains(ab)) continue;   // not Jade's kit (equipment, blessings, mounts)
            RetailType at; string abn = cat.TryGet(ab, out at) ? at.Name : ab.ToString();
            if (!visible(Ref(e, "Target") ?? default(EntityId))) continue;
            string key = e.TypeName == "Silence" ? "recall:Silence (SpellBlock trigger, generic)" : "recall:" + e.TypeName;
            Check(key, "explained", false, "t" + t.Number + " " + e.TypeName + " on " + Ref(e, "Target") + " ability " + abn + " dur " + F(e, "Duration", -1));
        }
        foreach (var e in used) T.Add("recall:" + e.TypeName + "|explained", true);
        // Stealth cast object: Duration = Stealth.Duration (+ Ambush BonusDuration) (cast pipeline + rite)
        foreach (var e in spawnedBuffs)
        {
            if (e.TypeId != D.Stealth.Id || TypeRef(e, "AbilityType") != D.StealthAbility) continue;
            var champ = Ref(e, "Owner") ?? default(EntityId);
            double want = D.Stealth.Single("Duration") + (ctx.HasRite(champ, D.AmbushRite) ? D.Ambush.Single("BonusDuration") : 0);
            Check("Stealth", "duration(cast, Ambush)", Math.Abs(F(e, "Duration", -1) - want) < 0.006, "t" + t.Number + " recorded " + F(e, "Duration", -1) + " predicted " + want);
        }

        // spawns (Explosive Shells)
        var usedSpawn = new HashSet<EntityState>(); var hiddenSpawn = new HashSet<int>();
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.Spawn))
        {
            if (!visible(kv.Value.Source)) { T.Add("(not visible to the recorder)|" + kv.Key + " spawn", true); hiddenSpawn.Add(kv.Value.TypeId); continue; }
            var m = spawnedOwned.FirstOrDefault(e => !usedSpawn.Contains(e) && e.TypeId == kv.Value.TypeId && owned[Id(e)] == kv.Value.Source);
            Check(kv.Key, "spawn:" + Name(cat, kv.Value.TypeId), m != null, "t" + t.Number + " predicted " + Name(cat, kv.Value.TypeId) + " " + kv.Value.Note);
            if (m == null) continue; usedSpawn.Add(m);
            var dir = Vec(m, "Direction"); if (dir.HasValue) Measure("ExplosiveShells spawn direction error (deg)", Math.Acos(Math.Max(-1, Math.Min(1, V2.Dot(V2.Norm(dir.Value), V2.Norm(kv.Value.Direction))))) * 180 / Math.PI);
        }
        foreach (var e in spawnedOwned)
        {
            if (e.TypeId != D.ExplosiveShellsProjectile.Id) continue;
            if (hiddenSpawn.Contains(e.TypeId) && !usedSpawn.Contains(e)) continue;
            if (!visible(owned[Id(e)])) continue;
            Check("recall:ExplosiveShellsProjectile spawn", "explained", usedSpawn.Contains(e), "t" + t.Number + " recorded shell spawn not predicted");
        }

        // consumption: predicted RemoveBuff vs recorded removal
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.RemoveBuff))
        {
            bool rec = removedBy.Keys.Any(e => e.TypeId == kv.Value.TypeId && Ref(e, "Target") == kv.Value.Target);
            Check(kv.Key, "consume:" + Name(cat, kv.Value.TypeId), rec, "t" + t.Number + " predicted consume of " + Name(cat, kv.Value.TypeId) + " on " + kv.Value.Target);
        }
        foreach (var kv in removedBy)
        {
            var e = kv.Key; if (e.TypeId != D.SurpriseShotBuff.Id && e.TypeId != D.BlastingPistolsBuff.Id) continue;
            EntityId champ; if (!owned.TryGetValue(Id(e), out champ)) continue;
            if (kv.Value.Record.Fields.Count != 0) continue;   // Duration / replaced / target died
            bool pred = effects.Any(x => x.Value.Kind == KitEffectKind.RemoveBuff && x.Value.TypeId == e.TypeId && x.Value.Target == Ref(e, "Target"));
            Check("recall:consume " + e.TypeName, "explained", pred, "t" + t.Number + " recorded consumption of " + e.TypeName + " on " + Ref(e, "Target"));
        }
        foreach (var kv in effects.Where(x => x.Value.Kind == KitEffectKind.ReduceCooldown)) T.Add("(cooldown, not on the wire)|" + kv.Key + " " + kv.Value.Note, true);
    }

    const double StatTol = 0.101;
    static string Name(RetailCatalog cat, int id) { RetailType t; return cat.TryGet(id, out t) ? t.Name : id.ToString(); }

    // ------------------------------------------------------------ report
    static readonly string[][] KitTable = {
        // object, family, decision, mechanism, check prefix(es) separated by ';'
        new[]{"RevolverShot","Projectile","script","flight = Projectile (consumed by the first hit); Damage 6 + EnergyGain 3; BlastingPistolsBuff +2/+2 for ShotCount 4 shots; Drive DriveDebuff per hit; Gunslinger -0.25 s Stealth cooldown (not on the wire)","RevolverShot"},
        new[]{"RevolverShotSecond","Projectile","script","same script (alternating barrel, SpawnOffset +0.15)","RevolverShotSecond"},
        new[]{"Snipe","Projectile","script","piercing flight = Projectile; Damage 38 x (1-0.35)^k per pierced target (+DeadlyFocus 5), EnergyGain 14; SurpriseShot stun; ShadowShot heal","Snipe"},
        new[]{"SnapShot","Projectile","script","EX Snipe: piercing; Damage 12 (+DeadlyFocus), Immobilize BuffDuration 1.5 (+SurpriseShot BonusDuration)","SnapShot"},
        new[]{"DisablingShot","Projectile","script","piercing; per target EnergyGain 7, Slow 0.15 / 1.2 s, SpellBlock 0.5 s (Delight: SpellBlockersDelight)","DisablingShot"},
        new[]{"JunkShot","Projectile","script","3 piercing pellets (helper not on the wire); Damage 6 + EnergyGain 4 per pellet; one knockback per target (distance by travelled distance, Duration 0.35); BlackPowder KnockbackWallEffect + wall Stun 0.5","JunkShot;KnockbackWallEffect(BlackPowder wall)"},
        new[]{"BlastVault","Movement","script","TravelBuff leap = Movement; bomb at the start position at ImpactDelay 0.1: Radius 2 Damage 8 + EnergyGain 5 + Stun 0.25 (ConcussionBomb 0.6); BlastingPistols / EvasiveMeasures owner buffs","BlastVault"},
        new[]{"ExtendedBlastVault","Movement","script","ExplosiveJump rite variant (MaxRange 8.4); BlastVault script","ExtendedBlastVault"},
        new[]{"Stealth","Effects","script","cast object; on spawn GradualHaste 1.5 (ThroughTheShadows +0.5 / 0.4) + SurpriseShot buff (rite); invisibility/reveal = Effects","Stealth"},
        new[]{"LesserStealth","Effects","script","EvasiveMeasures stealth (Duration 1.2, GradualHasteDuration 0.75); Stealth script","LesserStealth"},
        new[]{"SmokeBomb","Effects","script","EX Stealth: allies within Radius 3 get Stealth BuffDuration 2.4 (+Ambush), SmokeBombShield + Shield 32, FadingHaste 0.8","SmokeBomb"},
        new[]{"ExplosiveShellsChannel","Effects","script","channel (Cast/Effects energy); TickCount 4 shells on the TickOnImpact clock + spawn lag, along the synced Direction","ExplosiveShellsChannel;recall:ExplosiveShellsProjectile spawn"},
        new[]{"ExplosiveShellsProjectile","Projectile","script","flight = Projectile; Damage 28 + knockback 0.6/0.1 on the target, AreaDamage 16 within HitRadius 2 on other enemies; Shrapnel +2 + slow","ExplosiveShellsProjectile"},
        new[]{"BlastingPistolsBuff","Effects","script","shot ledger read by RevolverShot (consume after ShotCount)","BlastingPistolsBuff;recall:consume BlastingPistolsBuff;recall:BlastingPistolsBuff"},
        new[]{"SurpriseShot","Effects","exception","owner buff from Stealth (rite); consumed by Snipe/SnapShot (consume rows on those objects)","recall:SurpriseShot;recall:consume SurpriseShot"},
        new[]{"SmokeBombShield","Effects","exception","shield buff; amount comes with SmokeBomb's Shield effect","recall:SmokeBombShield"},
        new[]{"DriveDebuff","Effects","exception","Drive rite mark applied by RevolverShot; trigger after TriggerValue hits not scripted","recall:DriveDebuff"},
        new[]{"SpellBlockersDelight","Effects","exception","Delight SpellBlock variant applied by DisablingShot; its trigger (heal / silence) is the generic SpellBlock","recall:SpellBlockersDelight"},
        new[]{"RevolverShotRecharge","Cast","exception","RechargeBuff ammo reload (Cast pipeline); not a kit script",""},
        new[]{"FarewellPresentArea","Effects","exception","FarewellPresent rite area (ImpactDelay 1, Radius 2.4, Damage 12, knockback 0.8/0.15): trigger rule not identified","recall:FarewellPresentArea"},
    };
    static readonly string[][] RiteTable = {
        new[]{"BlastingPistolsUpgrade","script","BlastVault grants BlastingPistolsBuff; RevolverShot +BonusDamage/+BonusEnergy for ShotCount shots"},
        new[]{"DriveUpgrade","script","RevolverShot hit applies DriveDebuff (TriggerValue 4 -> TriggeredBuff not scripted)"},
        new[]{"GunslingerUpgrade","script","RevolverShot hit: Stealth cooldown -0.25 s (ReduceCooldown, not on the wire)"},
        new[]{"DeadlyFocusUpgrade","script","Snipe/SnapShot +DeadlyFocusBonusDamage 5"},
        new[]{"ShadowShotUpgrade","script","Snipe/SnapShot hit heals Jade Healing 12"},
        new[]{"SurpriseShotUpgrade","script","Stealth grants SurpriseShot; next Snipe stuns (StunDuration + BaseBonusDuration), SnapShot +BonusDuration"},
        new[]{"ExplosiveJumpUpgrade","generic","ability swap BlastVault -> ExtendedBlastVault (Rites engine)"},
        new[]{"EvasiveMeasuresUpgrade","script","BlastVault grants LesserStealth"},
        new[]{"ConcussionBombUpgrade","script","BlastVault stun ConcussionBombDuration 0.6"},
        new[]{"AmbushUpgrade","script","Stealth / Smoke Veil +BonusDuration 0.3 (cast pipeline for Stealth itself); Snipe cooldown -3 s (not on the wire)"},
        new[]{"ThroughTheShadowsUpgrade","script","GradualHaste +0.5 s, HasteFactor 0.4"},
        new[]{"FarewellPresentUpgrade","exception","FarewellPresentArea on stealth end (rule not identified)"},
        new[]{"DelightUpgrade","script","DisablingShot applies SpellBlockersDelight instead of SpellBlock"},
        new[]{"DesperadoUpgrade","exception","ammo (DesperadoAmmo, RechargeBuff): Cast pipeline"},
        new[]{"MagicBulletUpgrade","generic","DisablingShot BonusRange (synced Range from the replay seed)"},
        new[]{"BlackPowderUpgrade","script","JunkShot knockback KnockbackWallEffect (+KnockbackBonus), wall stop Stun BuffDuration 0.5 via WallCollisionBuffType payload"},
        new[]{"ShrapnelUpgrade","script","ExplosiveShells +BonusDamage 2, Slow 0.5 / 2 s"},
    };

    static readonly List<string> Findings = new List<string> {
        "Jade's retail folder is Characters\\Gunner (champion type Gunner 65687534 = roster ledger Jade id). No v410 recording has a Gunner; evidence = the v409 recordings (installed ClientReplays + Old\\409\\ClientReplays extras) decoded with dataserver/data/v409; v409 gameplay is the v410 gameplay (only SharedSeason* types differ), constants come from the v410 catalog.",
        "Synced projectile Range = constant Range - SpawnOffset.y for every Jade projectile (RevolverShot 7.6-0.6 = 7, DisablingShot 10.5-1 = 9.5, ExplosiveShells 12-0.3 = 11.7, JunkShot 5.5-0.5 = 5, Snipe/SnapShot 11.5): ProjectileDef.SyncedRange holds.",
        "Disabling Shot is consumed by its first hit although PiercingProjectile=True (removal carries Target); registered as a ProjectileRule (Piercing=false) by JadeKit.Install. Per hit: EnergyGain 7, Slow 0.15 / 1.2 s, SpellBlock (Delight: SpellBlockersDelight) 0.5 s. A target that is casting when hit gets SpellBlock.CastTriggeredBuff (Silence) 1.2 s at once instead (partial: decided from the target's previous-tick CastingAbilityType; casts about to release are over-predicted, see '(research) silence when casting').",
        "Junk Shot (EX, JunkShotAbility EnergyCost 25): pellets give no EnergyGain (0 of 13 hit ticks); one knockback per target per cast, pushed from the fan origin (pellet StartPosition - Direction x BackwardsOffset 1.2) to the target (direction partial: 16/22 within 0.35 m on 8 recordings); distance = MaxKnockbackRange - (Max - Min) x clamp(Speed x pelletAge / Range) (5.90 / 4.92 / 3.95 / 2.98 / 2.02 m for ages 1..5 ticks with BlackPowder), x (1 + KnockbackBonus 0.25) with BlackPowder, which also swaps the type to KnockbackWallEffect (no movement influence) whose wall stop applies Stun 0.5 (WallCollisionBuffType payload). KnockbackDistanceMultiplier 6 plays no part in the measured distances.",
        "Snipe: per pierced target Damage 38 x (1 - DamageReductionPerHit 0.35)^k, EnergyGain 14. It stuns (Stun, StunDuration 0.5) when the cast started in stealth (Stealth live at release or ended within the 1.6 s cast); SurpriseShot rite adds BaseBonusDuration 0.3 and a live SurpriseShot buff adds BonusDuration 0.5 (0.5 / 0.8 / 1.3 s seen). The SurpriseShot buff is consumed by the release, or ends with the stealth unless a Snipe / Snap Shot cast is in progress.",
        "Snap Shot: Damage 12 + Immobilize 1.5 s per pierced target, no energy (EX).",
        "Blast Vault: the bomb explodes at the cast position at age >= ImpactDelay 0.1 s (spawn + 3 ticks): Radius 2 Damage 8, EnergyGain 5 per enemy, Stun 0.25. EvasiveMeasures grants LesserStealth 1.2 s on the landing (removal) tick, whose GradualHaste is 0.75 s.",
        "Stealth: cast object Duration 2.4 (+ Ambush BonusDuration 0.3); on spawn GradualHaste 1.5 s (LesserStealth 0.75) and, with the SurpriseShot rite, the SurpriseShot buff. Smoke Veil: allies in Radius 3 get Stealth 2.4 (+Ambush), SmokeBombShield + Shield 32, GradualHaste (FadingHaste) 0.8 on the spawn tick.",
        "Explosive Shells: 4 shells along the synced channel Direction on the Ticks clock (TickOnImpact, k x 1.5/3 s, one-frame look-ahead, first shell on spawn+1). Shell hit: Damage 28 + Knockback 0.6/0.1 along the flight; other enemies within HitRadius 2 take AreaDamage 16 and the same knockback.",
        "Revolver Shot: Damage 6 + EnergyGain 3 on the first character hit. Drive rite: the first hit applies DriveDebuff; hits on a live DriveDebuff count; the TriggerValue-th (4th) grants Haste 1.5 s on Jade (TriggeredBuff) and removes the debuff (removal payload 1572354605 on the shot). DriveDebuff also ends early for an unidentified reason (often 1-2 ticks after a re-application), which leaves some re-applications / triggers unexplained.",
        "Not Jade's kit (excluded from recall): Haste 2 s + Slow 0.2/2 s + EffectEventSpell on hits while Pestilus' MothDebuff is on Jade (owner Jade, no AbilityType), RevolverShot damage x1.15 seen while that debuff was on Jade (cause not verified), arena equipment buffs (ArenaEquipment*), mounts.",
    };
    static readonly string[] LibraryRequests = {
        "KitRegistry: shared generic types (KnockbackWallEffect, Stun, Slow) can only hold one script; the BlackPowder wall stun is expressed as a Knockback Payload (WallCollisionBuffType / WallCollisionBuffDuration) that the host's KnockbackWallEffect must apply on a wall stop (generic rule; the gate implements it host-side).",
        "Movement/KnockbackRules: JunkShot declares KnockbackDistanceMultiplier / Min / MaxKnockbackRange (distance scales with the pellet's travelled distance) and BlackPowder swaps KnockbackType to KnockbackWallEffect with KnockbackBonus; KnockbackRules.For(JunkShot) returns the MaxRange spec. A distance-scaled variant would remove the kit-side formula.",
        "Cast: RevolverShotRecharge (RechargeBuff with per-shot Duration, Replaced on the next shot) and the alternating RevolverShot/RevolverShotSecond ability (AbilityNext, AbilityResetTime) are Cast-pipeline ammo mechanics; Desperado ammo too.",
        "Effects: SpellBlock (SpellBlock / SpellBlockersDelight) -> Silence SilenceBlockDuration when the holder casts is a generic CastTriggeredBuff rule; the recorded Silence spawns are counted under 'recall:Silence (SpellBlock trigger, generic)'.",
        "Projectile: piercing projectiles sync their pierce list in the Targets state (the host should write it from Projectile.PierceHits).",
    };

    static void WriteReport(string outPath, List<object> replays, RetailCatalog cat, int nFiles)
    {
        var table = new List<object>();
        int tn = 0, tp = 0;
        foreach (var row in KitTable)
        {
            var prefixes = row[4].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var keys = T.C.Keys.Where(k => prefixes.Any(p => k.StartsWith(p + "|", StringComparison.Ordinal))).ToList();
            int n = keys.Sum(k => T.C[k][0]), p2 = keys.Sum(k => T.C[k][1]); tn += n; tp += p2;
            var checks = keys.ToDictionary(k => k, k => (object)(T.C[k][1] + "/" + T.C[k][0]));
            int[] cv; Coverage.TryGetValue(row[0], out cv);
            string status = n == 0 ? (row[2] == "script" ? "scripted, no v409 checks" : row[2] + ", no v409 checks") : 100.0 * p2 / n >= 95 ? row[2] == "script" ? "scripted, gated" : row[2] + ", gated" : row[2] == "script" ? "scripted, partial" : row[2] + ", partial";
            table.Add(new Dictionary<string, object> { { "object", row[0] }, { "family", row[1] }, { "decision", row[2] }, { "mechanism", row[3] }, { "status", status }, { "spawnsSeen", cv != null ? cv[0] : 0 }, { "checks", n }, { "pass", p2 }, { "rate", Rate(p2, n) }, { "byCheck", checks } });
            Out.WriteLine(row[0].PadRight(26) + " " + row[2].PadRight(9) + " " + (Rate(p2, n) ?? "-") + "% n=" + n + "  " + string.Join("  ", checks.Select(kv => kv.Key.Substring(kv.Key.IndexOf('|') + 1) + " " + kv.Value)));
        }
        var listed = new HashSet<string>(KitTable.Select(r => r[0]).Concat(RiteTable.Select(r => r[0])));
        var others = cat.Types.Where(x => x.Path != null && x.Path.StartsWith(JadeData.Folder, StringComparison.Ordinal) && !listed.Contains(x.Name)).OrderBy(x => x.Name)
            .Select(x => (object)new Dictionary<string, object> { { "object", x.Name }, { "decision", x.Name == "Gunner" ? "champion" : x.Is("Ability") ? "generic (Cast pipeline)" : x.Name.EndsWith("AimPreview") ? "presentation (client aim preview)" : x.Name == "JunkShotFireHelper" ? "exception (cast helper, not on the wire; pellets come from the replay seed)" : x.Name == "DriveMimicDebuff" ? "exception (Drive mimic variant, not seen)" : "unclassified" } }).ToList();
        var rites = RiteTable.Select(r => (object)new Dictionary<string, object> { { "rite", r[0] }, { "decision", r[1] }, { "mechanism", r[2] } }).ToList();
        var dist = Dist.ToDictionary(kv => kv.Key, kv => { var l = kv.Value.OrderBy(x => x).ToList(); return (object)new Dictionary<string, object> { { "n", l.Count }, { "median", Math.Round(l[l.Count / 2], 3) }, { "p90", Math.Round(l[(int)(l.Count * 0.9)], 3) }, { "max", Math.Round(l[l.Count - 1], 3) } }; });
        var scripts = JadeKit.Scripts.Select(s => (object)new Dictionary<string, object> { { "script", s.GetType().Name }, { "types", s.Types }, { "mechanism", s.Mechanism } }).ToList();
        var measured = typeof(JadeKit.Measured).GetFields().ToDictionary(f => f.Name, f => f.GetValue(null));
        int allN = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[0]), allP = T.C.Where(kv => !kv.Key.StartsWith("(")).Sum(kv => kv.Value[1]);
        var cov = Coverage.ToDictionary(kv => kv.Key, kv => (object)new Dictionary<string, object> { { "spawned", kv.Value[0] }, { "scripted", kv.Value[1] } });
        var report = new Dictionary<string, object> {
            { "scope", "Jade kit scripts (dataserver/Kits/Jade; retail folder Characters\\Gunner, champion type Gunner 65687534) replay-seeded against the v409 recordings with a Gunner (no v410 evidence exists), decoded with the v409 schema (dataserver/data/v409). Effects predicted by the scripts are compared with the recorded server on the same tick. Flights use the Projectile component on the recorded spawn seed; pierce hits use the synced Targets list." },
            { "summary", new Dictionary<string, object> { { "recordings", nFiles }, { "kitTableChecks", tn }, { "kitTablePass", tp }, { "kitTableRate", Rate(tp, tn) }, { "allAttributedChecks", allN }, { "allAttributedPass", allP }, { "allAttributedRate", Rate(allP, allN) } } },
            { "coverage", cov }, { "replays", replays }, { "measuredSwitches", measured }, { "kitTable", table }, { "riteTable", rites }, { "otherObjects", others }, { "checks", T.Json() }, { "distributions", dist },
            { "failures", Fails.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "scripts", scripts }, { "findings", Findings }, { "libraryRequests", LibraryRequests },
            { "notScored", "'(not visible to the recorder)' rows are predictions whose owner or target was out of the recording client's sight; '(none predicted)' / '(mixed)' rows are stat rises with no or several predicted causes; '(cooldown, not on the wire)' counts Gunslinger reductions. recall:* rows count recorded Jade-owned kit spawns explained by a prediction on the same tick." } };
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
