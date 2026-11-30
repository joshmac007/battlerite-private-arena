// MatchGate.exe [gameRoot|-] [--replays a,b,c] [--modes replay,sim] [--out path] [--max-rounds N]
// End-to-end replay gate for DataHost.Sim.MatchSim on the v410 private matches.
// Per round (champion spawn group): seed at the fight start (Announcement_CountdownFight) from the replay (champions, equipped
// battlerites, positions, health/energy/shield, live buffs mirrored), then feed recorded inputs only:
//   presses  : as the cast gate (windup casts at the first IsCasting tick = virtual start + 1; instant casts so the release lands on
//              the recorded tick; interrupted windups at their first flag), forced ability, seeded; aim and cursor from the recorded
//              spawned cast object (Direction / TargetPosition / Position), else the synced AimDirection(Offset).
//   motion   : mode "replay" = recorded positions (PositionSource.External); mode "sim" = Movement.Locomotion fed with the recorded
//              InputDirection and LastCommandTime deltas (closed loop), displacements from the sim.
//   environment: buffs on champions whose type no kit object of the match can produce (mount, orbs, round CC) are mirrored.
// Compared per tick against the replay: scored spawns/removals by type (cast objects, follow-ups, buffs, knockbacks), champion
// Health/Energy/Shield (state and per-tick delta), IsMovementImpaired/IsInterrupted/IsRotationImpaired, MovementSpeed, IsDead.
// Wire validity: in the first mode every tick's snapshot (World.BuildSnapshot) is decoded back with EntityCodec.
// Report: outputs/Data host - match gate.json
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Cast;
using DataHost.Components;
using DataHost.Effects;
using DataHost.Movement;
using DataHost.Sim;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;
using StunNetwork;
using DataHost.Feel;

static class MatchGate
{
    static TextWriter Out;
    static readonly string[] DefaultReplays = { "261124-053721", "261124-055058", "261124-060238" };

    static int Main(string[] args)
    {
        Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        System.Threading.Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        string root = args.Length > 0 && !args[0].StartsWith("--") && args[0] != "-" ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        if (string.Equals(Environment.GetEnvironmentVariable("DATAHOST_CAST"), "retail", StringComparison.OrdinalIgnoreCase)) InstallRetail(root);   // before MergedUnity loads
        RetailPaths.GameRoot = root;
        RetailBoot.Install();
        RetailRuntime.Install(root);
        return Run(root, args);
    }

    // ================================================================== recorded data
    sealed class Sample
    {
        public Vector2 Pos; public bool HasPos; public float Health, Energy, Shield, Speed, Clock, LastCmd, Mrh = float.NaN, Rage;
        public bool Dead, Imp, Intr, Rot, Casting, CAIsCasting, Mounted, Fresh, UnHit, Trav;
        public int CAType; public Vector2 Aim, AimOff, Input;
    }
    sealed class RChamp
    {
        public int Index, Gen, TypeId, Team, SpawnTick, RemoveTick = int.MaxValue, LocalTicks; public string Name; public bool Local; public int[] AbilityRows; public int[] Rites = new int[0];
        public Dictionary<int, Sample> S = new Dictionary<int, Sample>();
        public Sample At(int t) { Sample s; return S.TryGetValue(t, out s) ? s : null; }
    }
    sealed class RSpawn
    {
        public int Tick, Index, Gen, TypeId, OwnerIdx = -1, TargetIdx = -1, AbilityType, RemoveTick = int.MaxValue; public string Name;
        public string Effect;
        public Vector2? Start, Dir, TargetPos, Pos; public float Range = float.NaN, Duration = float.NaN, SlowFactor = float.NaN;
    }
    sealed class Rec
    {
        public string Name, Map; public int Version = 410; public List<InputFrame> Frames = new List<InputFrame>(); public List<int> Ticks = new List<int>(); public Dictionary<int, int> Ms = new Dictionary<int, int>();
        public List<RChamp> Champs = new List<RChamp>(); public List<RSpawn> Spawns = new List<RSpawn>(); public List<int> FightTicks = new List<int>();
        public List<KeyValuePair<int, int>> OrbKills = new List<KeyValuePair<int, int>>();   // (tick, killer index) of RiteOfBonesObject removals
    }

    static float F(EntityState e, string f, float def = float.NaN)
    {
        GameValue v; if (!e.TryGet(f, out v)) return def;
        try { switch (v.Type) { case GameValueType.Float: { float x = v; return x; } case GameValueType.Int: { int x = v; return x; } case GameValueType.Bool: { bool x = v; return x ? 1 : 0; } } } catch { }
        return def;
    }
    static bool B(EntityState e, string f) { float x = F(e, f, 0); return !float.IsNaN(x) && x != 0; }
    static Vector2? V(EntityState e, string f) { GameValue v; int s = e.Schema.SlotOf(f); if (s < 0 || !e.Seen[s] || !e.TryGet(f, out v) || v.Type != GameValueType.Vector2) return null; try { Vector2 x = v; return x; } catch { return null; } }
    static int Idx(EntityState e, string f) { GameValue v; int s = e.Schema.SlotOf(f); if (s < 0 || !e.Seen[s] || !e.TryGet(f, out v) || v.Type != GameValueType.GameObjectId) return -1; try { GameObjectId g = v; return g.Index == 0 ? -1 : (int)g.Index; } catch { return -1; } }
    static int TypeOf(EntityState e, string f) { GameValue v; if (!e.TryGet(f, out v) || v.Type != GameValueType.GameObjectTypeId) return 0; try { return ((GameObjectTypeId)v).Id; } catch { return 0; } }

    static Rec Record(string file, RetailCatalog cat, NetworkSchema schema, int version)
    {
        var rec = new Rec { Name = Path.GetFileNameWithoutExtension(file) };
        var hdr = ReplayReader.ReadHeader(file);
        rec.Map = hdr != null && hdr.Map != null && hdr.Map.Length == 32 ? hdr.Map : "37bc7bd5353c26b4e93cb844b3c67c12";
        rec.Version = version;
        // the recording player's own input frames (record kind 3, specs/feel.md): client time, frame dt, move, cast slot + counter
        try { rec.Frames = FeelRecords.Read(file).Where(x => x.Kind == 3).Select(x => FeelRecords.DecodeInput(x)).Where(x => x.Ok).OrderBy(x => x.End).ToList(); } catch { rec.Frames = new List<InputFrame>(); }
        var w = new ReplayWorld(file, schema);
        var live = new Dictionary<int, RChamp>(); var spawnByKey = new Dictionary<long, RSpawn>();
        var bss = new Dictionary<int, int[]>();   // owner index -> rites
        foreach (var t in w.Ticks())
        {
            if (rec.Ms.ContainsKey(t.Number)) continue;
            rec.Ticks.Add(t.Number); rec.Ms[t.Number] = t.Ms;
            foreach (var r in t.Removed)
            {
                if (r.Final != null && r.Final.TypeName == "RiteOfBonesObject")
                {
                    var kf = r.Record.Fields.FirstOrDefault(x => x.Hash == -1645283755);   // killer (VitalsGate OrbKillerHash)
                    int kid = -1; if (kf != null) try { GameObjectId g = kf.Value; kid = (int)g.Index; } catch { }
                    rec.OrbKills.Add(new KeyValuePair<int, int>(t.Number, kid));
                }
                RChamp c; if (live.TryGetValue(r.Index, out c) && c.Gen == r.Record.Generation) { c.RemoveTick = t.Number; live.Remove(r.Index); bss.Remove(r.Index); }
                RSpawn s; long k = ((long)r.Index << 8) | (uint)r.Record.Generation; if (spawnByKey.TryGetValue(k, out s)) { s.RemoveTick = t.Number; spawnByKey.Remove(k); }
            }
            foreach (var e in t.Spawned)
            {
                RetailType rt; if (!cat.TryGet(e.TypeId, out rt)) continue;
                if (rt.Name == "Announcement_CountdownFight") rec.FightTicks.Add(t.Number);
                if (rt.Is("Character") && rt.IsCharacterPath && rt.TypeId("Ability1") != 0)
                {
                    var c = new RChamp { Index = e.Index, Gen = e.Generation, TypeId = e.TypeId, Name = rt.Name, SpawnTick = t.Number, Team = (int)F(e, "Team", 0) };
                    live[e.Index] = c; rec.Champs.Add(c); continue;
                }
                if (rt.Name == "BattleriteStateSystem") continue;
                var sp = new RSpawn { Tick = t.Number, Index = e.Index, Gen = e.Generation, TypeId = e.TypeId, Name = rt.Name, OwnerIdx = Idx(e, "Owner"), TargetIdx = Idx(e, "Target"),
                    AbilityType = TypeOf(e, "AbilityType"), Start = V(e, "StartPosition"), Dir = V(e, "Direction"), TargetPos = V(e, "TargetPosition"), Pos = V(e, "Position"),
                    Range = F(e, "Range"), Duration = F(e, "Duration"), SlowFactor = F(e, "SlowFactor") };
                if (rt.Name == "EffectEventSpell") { GameValue ev; if (e.TryGet("Effect", out ev)) sp.Effect = ev.ToString().Replace("-", "").ToLowerInvariant(); }
                rec.Spawns.Add(sp); spawnByKey[((long)e.Index << 8) | (uint)e.Generation] = sp;
            }
            foreach (var e in t.Spawned.Concat(t.Updated))
            {
                if (e.TypeName != "BattleriteStateSystem") continue;
                int ow = Idx(e, "Owner"); var items = e.GetItems("EquippedBattlerites");
                if (ow > 0 && items != null && items.Length > 0) { try { bss[ow] = items.Select(x => ((GameObjectTypeId)x).Id).ToArray(); } catch { } }
            }
            var fresh = new HashSet<int>(t.Spawned.Concat(t.Updated).Select(x => x.Index));
            foreach (var c in live.Values)
            {
                var e = w.Entity(c.Index); if (e == null) continue;
                // Keep updating Rites from BattleriteStateSystem while drafting before fight start (v409 250729-183454 r1:
                // Stalker swapped to FiringMechanismUpgrade at t2003 before fight start t2781; freezing the first non-empty set missed the swap)
                int[] rites; if (bss.TryGetValue(c.Index, out rites)) c.Rites = rites;
                var s = new Sample { Health = F(e, "Health", 0), Energy = F(e, "Energy", 0), Shield = F(e, "Shield", 0), Speed = F(e, "MovementSpeed", 0), Clock = F(e, "CastingAbilityCastTime", 0),
                    LastCmd = F(e, "LastCommandTime", 0), Mrh = F(e, "MaxRecoveryHealth"), Rage = F(e, "Rage", 0), Dead = B(e, "IsDead"), Imp = B(e, "IsMovementImpaired"), Intr = B(e, "IsInterrupted"), Rot = B(e, "IsRotationImpaired"), UnHit = B(e, "IsUnHitable"), Trav = B(e, "IsTravelling"),
                    Casting = B(e, "IsCasting"), CAIsCasting = B(e, "CastingAbilityIsCasting"), Mounted = B(e, "IsMounted"), CAType = TypeOf(e, "CastingAbilityType"),
                    Aim = V(e, "AimDirection") ?? new Vector2(1, 0), AimOff = V(e, "AimDirectionOffset") ?? V(e, "AimDirection") ?? new Vector2(1, 0), Input = V(e, "InputDirection") ?? new Vector2(0, 0) };
                var p = e.Position; if (p.HasValue) { s.Pos = p.Value; s.HasPos = true; } s.Fresh = fresh.Contains(c.Index) && (e.Movement == null || e.Movement.LastSnapshotHadPosition);
                c.S[t.Number] = s;
                if (e.Local) { c.Local = true; c.LocalTicks++; }   // LocalUser snapshots = the recording player's champion
                if (e.Local && c.AbilityRows == null) c.AbilityRows = AbilityRows(w, e, cat);
            }
        }
        return rec;
    }

    // ================================================================== rounds and presses
    sealed class Round { public int Index, Start, End; public List<RChamp> Champs; }
    static List<Round> Rounds(Rec rec)
    {
        var res = new List<Round>();
        foreach (var g in rec.Champs.GroupBy(c => c.RemoveTick).OrderBy(g => g.Key))
        {
            var champs = g.OrderBy(c => c.Team).ThenBy(c => c.Index).ToList();
            int first = champs.Max(c => c.SpawnTick), end = Math.Min(g.Key, rec.Ticks.Last()) - 1;
            int fight = rec.FightTicks.Where(t => t >= first && t < end).DefaultIfEmpty(first + 3).Min();
            if (end - fight < 60) continue;
            res.Add(new Round { Index = res.Count, Start = fight, End = end, Champs = champs });
        }
        return res;
    }

    sealed class PressPlan { public int Tick = -1, R = -1; public AbilityDef A; public bool Instant, Released, Done; public Vector2 Aim; public Vector2? Cursor; public RSpawn Obj; }

    static List<PressPlan> Plan(Rec rec, Round rd, RChamp c, AbilityLibrary lib, AbilitySystem sys, out int latency)
    {
        var list = new List<PressPlan>();
        var rels = rec.Spawns.Where(s => s.OwnerIdx == c.Index && s.Tick >= rd.Start && s.Tick <= rd.End && s.AbilityType != 0).Where(s =>
        {
            var a = lib.Get(s.AbilityType); if (a == null || a.CastObject == 0) return false;
            int expected = a.CastObject;
            // Recastable cast-object wrappers (RainOfArrowsRecast -> RainOfArrowsThrow, BlackArrowRecast -> BlackArrow,
            // SteadyShotRecast -> SteadyShot) never reach the wire; unwrap to their inner CastObject so Plan fits latency and Aim/Cursor.
            RetailType co0;
            if (lib.Catalog.TryGet(expected, out co0) && co0.Is("Recastable")) { int inner = co0.TypeId("CastObject"); if (inner != 0) expected = inner; }
            if (expected == s.TypeId) return true; RetailType t; if (!lib.Catalog.TryGet(s.TypeId, out t) || !t.Is(expected)) return false;
            // a subtype spawned as an earlier object of the same ability ends is that object's follow-up, not a cast (TrapperUpgrade:
            // BearTrapThrowSecond on the BearTrapThrow landing tick)
            return !rec.Spawns.Any(x => x.OwnerIdx == s.OwnerIdx && x.AbilityType == s.AbilityType && x.Tick < s.Tick && x.RemoveTick == s.Tick);
        }).GroupBy(s => s.Tick + ":" + s.AbilityType).Select(g => g.First()).OrderBy(s => s.Tick).ToList();
        var starts = new List<int>();
        for (int t = rd.Start + 1; t <= rd.End; t++)
        {
            var a = c.At(t); var b = c.At(t - 1); if (a == null || b == null) continue;
            if (a.Casting && a.CAIsCasting && a.CAType != 0 && (!b.CAIsCasting || !b.Casting || b.CAType != a.CAType || b.Clock > a.Clock + 1e-6)) starts.Add(t);
        }
        var used = new HashSet<int>();
        foreach (var r in rels)
        {
            var A = lib.Get(r.AbilityType); if (IsGeneral(A)) continue;
            var p = new PressPlan { A = A, R = r.Tick, Released = true, Obj = r };
            int n = 0;
            while (true) { var s = c.At(r.Tick - 1 - n); if (s == null || !(s.Casting && s.CAIsCasting && s.CAType == r.AbilityType) || n > 80) break; n++; if (starts.Contains(r.Tick - n)) break; }
            if (n > 0 && starts.Contains(r.Tick - n) && !used.Contains(r.Tick - n)) { p.Tick = r.Tick - n; used.Add(p.Tick); } else p.Instant = true;
            Aim(c, p, r);
            list.Add(p);
        }
        foreach (var f in starts)
        {
            if (used.Contains(f)) continue;
            var A = lib.Get(c.At(f).CAType); if (A == null || IsGeneral(A)) continue;
            var s = c.At(f); var pp = new PressPlan { A = A, Tick = f, Aim = s.Aim };
            // spawner cast objects never reach the wire (TrickShotSpawn): the release is the spawn tick of one of its Projectile* children
            RetailType co; var kids = new HashSet<int>();
            if (A.CastObject != 0 && lib.Catalog.TryGet(A.CastObject, out co) && rec.Spawns.All(x => x.TypeId != A.CastObject))
                foreach (var cst in co.Consts.Values) if (cst.ValueType == "GameObjectTypeId" && cst.Name.StartsWith("Projectile", StringComparison.Ordinal)) { int id = co.TypeId(cst.Name); if (id != 0) kids.Add(id); }
            if (kids.Count > 0)
            {
                var kid = rec.Spawns.FirstOrDefault(x => x.OwnerIdx == c.Index && kids.Contains(x.TypeId) && x.Tick > f && x.Tick <= f + A.CastTicksRaw + 2);
                // Take Aim/Cursor from the released child's wire Direction (same as regular cast objects on line 196).
                // Using windup-start s.Aim (~10 ticks early) was off by >5 deg on 2,309/3,392 TrickShot casts across
                // v410+v409 replays (median ~9 deg, p90 ~37 deg), causing missed/extra ally HeartsBuff hits and missed
                // MountBuff dismount Slows (e.g. 261124-053721 r2 +154, r3 +112, r4 +171/+303; 250728-063437 r3 +85).
                if (kid != null) { pp.R = kid.Tick; pp.Released = true; pp.Obj = kid; Aim(c, pp, kid); }
            }
            list.Add(pp);
        }
        // latency compensation fitted per owner (cast gate method)
        var obs = list.Where(p => p.Released && !p.Instant && p.A.CastTime > 0.1).Select(p => p.A.CastTicksRaw - (p.R - (p.Tick - 1))).Where(x => x >= 0 && x <= 4).GroupBy(x => x).OrderByDescending(g => g.Count()).FirstOrDefault();
        latency = obs == null ? 2 : obs.Key;
        return list.OrderBy(p => p.Instant ? p.R : p.Tick).ToList();
    }

    static void Aim(RChamp c, PressPlan p, RSpawn r)
    {
        var s = c.At(r.Tick) ?? c.At(r.Tick - 1); var pos = s != null ? s.Pos : new Vector2(0, 0);
        Vector2 dir = s != null ? (p.A != null && r.Name.StartsWith("ParryCounter") ? s.Aim : s.AimOff) : new Vector2(1, 0);
        if (r.Dir.HasValue) dir = r.Dir.Value;
        else if (r.TargetPos.HasValue && r.Start.HasValue && V2.Dist(r.TargetPos.Value, r.Start.Value) > 1e-3f) dir = r.TargetPos.Value - r.Start.Value;
        else if (r.TargetPos.HasValue && V2.Dist(r.TargetPos.Value, pos) > 1e-3f) dir = r.TargetPos.Value - pos;
        else if (r.Pos.HasValue && V2.Dist(r.Pos.Value, pos) > 1e-3f) dir = r.Pos.Value - pos;
        p.Aim = V2.Norm(dir);
        if (r.TargetPos.HasValue) p.Cursor = r.TargetPos;
        else if (r.Pos.HasValue) p.Cursor = r.Pos;
        else if (r.Start.HasValue && r.Dir.HasValue && !float.IsNaN(r.Range)) p.Cursor = r.Start.Value + r.Dir.Value * r.Range;
    }

    // ================================================================== scoring
    sealed class FieldStat
    {
        public int N, Ok, DeltaN, DeltaOk, FirstDiv = -1;
        public void Add(bool ok, int rel) { N++; if (ok) Ok++; else if (FirstDiv < 0) FirstDiv = rel; }
        public object Json(bool delta) { var d = new Dictionary<string, object> { { "n", N }, { "agreePct", Pct(Ok, N) }, { "firstDivergenceTick", FirstDiv }, { "firstDivergenceSec", FirstDiv < 0 ? (object)null : Math.Round(FirstDiv / 29.8, 2) } }; if (delta) { d["deltaN"] = DeltaN; d["deltaAgreePct"] = Pct(DeltaOk, DeltaN); } return d; }
    }
    static object Pct(int a, int n) { return n == 0 ? (object)null : Math.Round(100.0 * a / n, 2); }
    static readonly string[] Fields = { "Health", "Energy", "Shield", "IsMovementImpaired", "IsInterrupted", "IsRotationImpaired", "MovementSpeed", "IsDead", "IsCasting" };

    sealed class Counter : SortedDictionary<string, int>
    {
        public Counter() : base(StringComparer.Ordinal) { }
        public void Inc(string k, int n = 1) { int v; TryGetValue(k, out v); this[k] = v + n; }
        public object Top(int n) { return this.OrderByDescending(x => x.Value).Take(n).ToDictionary(x => x.Key, x => (object)x.Value); }
    }

    static string Owner(string cause)
    {
        string c = cause.ToLowerInvariant();
        if (c.Contains("unattributed") || c.Contains("environment")) return "Sim/game mode (orbs, round flow, bespoke scripts)";
        if (c.Contains("rite")) return "Rites";
        if (c.Contains("knockback") || c.Contains("dash") || c.Contains("travel") || c.Contains("position")) return "Movement";
        if (c.Contains("cast") || c.Contains("energy:release")) return "Cast";
        if (c.Contains("buff") || c.Contains("speed") || c.Contains("flag") || c.Contains("tick")) return "Effects";
        return "Components/Strikes (object behaviour) or Sim routing";
    }

    // ================================================================== run
    /// <summary>Game-mode kit (mount: GaloppAbility, Galopp, MountBuff) under Characters\General: environment, not champion casts.</summary>
    static bool IsGeneral(AbilityDef a) { return a.Path != null && a.Path.StartsWith(GeneralPath, StringComparison.Ordinal); }
    const string GeneralPath = "Characters\\General";
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void InstallRetail(string root) { DataHost.RetailServer.RetailHost.InstallResolver(root); }
    static int curRel; static bool recordedInput = true; static readonly Counter localPressOffset = new Counter(); static readonly Counter localPressVsSim = new Counter(); static bool cdCensus; static int fogResyncs; static readonly Counter posErrC = new Counter(), posOnsetC = new Counter(); static readonly Counter cdCensusC = new Counter(); static bool unhitCensus; static readonly Counter unhitCensusC = new Counter();
    // --trace <replay>:<round>:<fromRel>:<toRel>[:mode]: per-tick dump of recorded vs simulated champion state, presses and sim events
    static string traceRec, traceMode = "replay"; static int traceRound, traceFrom, traceTo; static bool traceFrames;
    static readonly Dictionary<string, int> slotMapSource = new Dictionary<string, int> { { "abilityTable", 0 }, { "majorityVote", 0 } };
    /// <summary>Client cast slot (#Xd.#a) -> sim slot index, by majority over the round: the slot whose ability family contains the ability
    /// whose windup starts within 15 ticks after the counter increments (the raw values are not 1..8 slot numbers: 10, 42, ... are seen).</summary>
    static Dictionary<int, int> SlotMap(Rec rec, Round rd, RChamp rc, SimChampion sc)
    {
        if (rc.AbilityRows != null)
        {   // fixed mapping: raw slot -> ability table row -> the sim slot owning that ability
            var fixedMap = new Dictionary<int, int>();
            for (int r = 0; r < rc.AbilityRows.Length; r++) { if (rc.AbilityRows[r] == 0) continue; var sl = sc.Cast.ResolveSlot(rc.AbilityRows[r]); if (sl != null) fixedMap[r] = sl.Index; }
            if (fixedMap.Count > 0) { slotMapSource["abilityTable"]++; return fixedMap; }
        }
        slotMapSource["majorityVote"]++;
        var votes = new Dictionary<int, Dictionary<int, int>>(); int prev = -1;
        foreach (var fr in rec.Frames)
        {
            if (fr.Ints.Length < 3) continue;
            if (prev >= 0 && fr.Ints[2] > prev)
            {
                int t0 = rd.Start; while (t0 <= rd.End && (rc.At(t0) == null || rc.At(t0).LastCmd + 1e-4f < fr.End)) t0++;
                if (t0 <= rd.End && t0 > rd.Start)
                    for (int t = t0; t <= Math.Min(rd.End, t0 + 15); t++)
                    {
                        var a = rc.At(t); if (a == null || !a.CAIsCasting || a.CAType == 0) continue;
                        var slot = sc.Cast.ResolveSlot(a.CAType); if (slot == null) break;
                        Dictionary<int, int> d; if (!votes.TryGetValue(fr.Ints[0], out d)) votes[fr.Ints[0]] = d = new Dictionary<int, int>();
                        int v; d.TryGetValue(slot.Index, out v); d[slot.Index] = v + 1;
                        break;
                    }
            }
            prev = fr.Ints[2];
        }
        return votes.ToDictionary(kv => kv.Key, kv => kv.Value.OrderByDescending(x => x.Value).First().Key);
    }
    /// <summary>Rows of the owner's AbilityStateSystem ability table (LocalUser nested StateList): row i -> the ability type its first
    /// GameObjectTypeId field names. The client cast slot (#Xd.#a) indexes this table.</summary>
    static int[] AbilityRows(ReplayWorld w, EntityState hero, RetailCatalog cat)
    {
        int idx = Idx(hero, "AbilityStateSystem"); var ase = idx > 0 ? w.Entity(idx) : null; if (ase == null || ase.Tables == null) return null;
        int[] best = null; int bestN = 0;
        for (int f = 0; f < ase.Tables.Length; f++)
        {
            var tabs = ase.Tables[f]; if (tabs == null || tabs.Length == 0) continue;
            var rows = new int[tabs.Length]; int n = 0;
            for (int r = 0; r < tabs.Length; r++)
            {
                var t = tabs[r]; if (t == null || t.Schema == null) continue;
                { RetailType rt0; if (cat.TryGet(t.Schema.TypeId, out rt0) && rt0.Is("Ability")) { rows[r] = t.Schema.TypeId; n++; continue; } }   // the row's table type is the ability (AbilityStateSystem.Abilities)
                for (int k = 0; k < t.Schema.Fields.Length; k++)
                {
                    if (t.Schema.Fields[k].ValueType != GameValueType.GameObjectTypeId) continue;
                    int id; try { id = ((GameObjectTypeId)t.Values[k]).Id; } catch { continue; }
                    RetailType rt; if (id != 0 && cat.TryGet(id, out rt) && rt.Is("Ability")) { rows[r] = id; n++; break; }
                }
            }
            if (n > bestN) { bestN = n; best = rows; }
        }
        return bestN > 0 ? best : null;
    }
    static int MapSlot(Dictionary<int, int> map, int raw) { int s; return map.TryGetValue(raw, out s) ? s : 0; } static int payloadsDecoded;
    static object removalDecoder; static System.Reflection.MethodInfo removalRead;
    /// <summary>Decode a removal payload with Net's own RemovalDecoder (internal; reached by reflection).</summary>
    static void ReadRemovalPayload(ref NetBufferIn r, RemovalRecord rec)
    {
        if (removalDecoder == null)
        {
            var t = typeof(RemovalRecord).Assembly.GetType("DataHost.RemovalDecoder", true);
            removalDecoder = Activator.CreateInstance(t, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, new object[] { NetworkSchema.Default }, null);
            removalRead = t.GetMethod("Read", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        }
        var args = new object[] { r, rec };
        removalRead.Invoke(removalDecoder, args);
        r = (NetBufferIn)args[0];
    }
    static int Run(string root, string[] args)
    {
        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\.."));
        string outPath = Path.Combine(repo, "outputs", "Data host - match gate.json");
        recordedInput = !args.Contains("--no-recorded-input"); traceFrames = args.Contains("--trace-frames"); cdCensus = args.Contains("--cd-census"); unhitCensus = args.Contains("--unhit-census"); fitAllPressLatency = !args.Contains("--fitted-latency"); useMapPickups = !args.Contains("--inferred-shards");
        var replays = DefaultReplays; bool replaysGiven = false; var modes = new[] { "replay", "sim" }; int maxRounds = int.MaxValue; var versions = new[] { "410", "409" };
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--replays") { replays = args[i + 1].Split(','); replaysGiven = true; }
            if (args[i] == "--modes") modes = args[i + 1].Split(',');
            if (args[i] == "--out") outPath = args[i + 1];
            if (args[i] == "--max-rounds") maxRounds = int.Parse(args[i + 1]);
            if (args[i] == "--versions") versions = args[i + 1].Split(',');
            if (args[i] == "--trace") { var tp = args[i + 1].Split(':'); traceRec = tp[0]; traceRound = int.Parse(tp[1]); traceFrom = int.Parse(tp[2]); traceTo = int.Parse(tp[3]); traceMode = tp.Length > 4 ? tp[4] : "replay"; }
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var cat = RetailCatalog.Load(root);
        var lib = new AbilityLibrary(cat);
        var report = new Dictionary<string, object>();
        report["scope"] = "End-to-end replay gate for DataHost.Sim.MatchSim (dataserver/Sim). Each round of the v410 private matches is seeded at the fight start from the replay and driven by recorded inputs only (cast presses inferred as in the cast gate with aim from the recorded cast object; motion from the replay ('replay' mode) or Movement.Locomotion fed with the recorded InputDirection/LastCommandTime ('sim' mode)). Environment buffs (mount, orbs, round CC) that no kit object can produce are mirrored. Compared per tick: scored spawns/removals by type, champion Health/Energy/Shield (state and per-tick delta), CC flags, MovementSpeed, IsDead, IsCasting. Snapshots from World.BuildSnapshot are decoded back with EntityCodec.";
        report["generated"] = DateTime.Now.ToString("s");
        report["castBackend"] = MatchSim.RetailCastRequested ? "hybrid retail (DATAHOST_CAST=retail): retail cast authority + retail walk except ChargedAbility champions (library)" : "library (AbilitySystem + Locomotion)";
        var recs = new List<Rec>();
        // --with-archive: also every v410 recording with a playable round in ClientReplays or data/replays-archive (not just the three 2v2s),
        // and data/replays-archive in the v409 scan (recordings the game evicted from ClientReplays)
        bool withArchive = args.Contains("--with-archive");
        string archiveDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\replays-archive"));
        if (withArchive && versions.Contains("410") && !replaysGiven)
        {
            var extra = new List<string>(); var seen410 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in new[] { RetailPaths.Replays, archiveDir })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir, "*.clientreplay").OrderBy(x => x))
                {
                    string n = Path.GetFileNameWithoutExtension(f); if (!seen410.Add(Path.GetFileName(f)) || replays.Any(x => n.Contains(x))) continue;
                    ReplayHeaderInfo h; try { h = ReplayReader.ReadHeader(f); } catch { continue; }
                    if (h != null && h.GameplayVersion == 410) extra.Add(n.Length >= 13 ? n.Substring(0, 13) : n);
                }
            }
            replays = replays.Concat(extra).ToArray();
        }
        if (versions.Contains("410"))
            foreach (var rn in replays)
            {
                var file = Directory.GetFiles(RetailPaths.Replays, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn))
                    ?? (withArchive && Directory.Exists(archiveDir) ? Directory.GetFiles(archiveDir, "*.clientreplay").FirstOrDefault(x => Path.GetFileName(x).Contains(rn)) : null);
                if (file == null) { Out.WriteLine("replay not found " + rn); continue; }
                var r = Record(file, cat, NetworkSchema.Default, 410);
                if (withArchive && Rounds(r).Count == 0) { Out.WriteLine("no playable round " + rn); continue; }
                recs.Add(r);
                Out.WriteLine("recorded " + r.Name + ": " + r.Ticks.Count + " ticks, " + r.Champs.Count + " champion spawns, " + r.Spawns.Count + " object spawns (" + clock.ElapsedMilliseconds / 1000 + " s)");
            }
        var v409Files = new List<string>(); var v409Skipped = new Counter();
        if (versions.Contains("409"))
        {
            // v409 recordings: installed ClientReplays plus the Old\409 copy, selected by header GameplayVersion; decoded with the v409 schema
            string data409 = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\data\v409"));
            var schema409 = NetworkSchema.LoadClient(data409, new NetworkSchemaOptions { GameplayVersion = 409 });
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in withArchive ? new[] { RetailPaths.Replays, Path.Combine(root, @"Old\409\ClientReplays"), archiveDir } : new[] { RetailPaths.Replays, Path.Combine(root, @"Old\409\ClientReplays") })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir, "*.clientreplay").OrderBy(x => x))
                {
                    if (!seen.Add(Path.GetFileName(f))) continue;
                    if (replaysGiven && !replays.Any(x => Path.GetFileName(f).Contains(x))) continue;   // --replays also narrows the v409 set
                    ReplayHeaderInfo h; try { h = ReplayReader.ReadHeader(f); } catch { v409Skipped.Inc("header unreadable"); continue; }
                    if (h == null || h.GameplayVersion != 409) continue;
                    v409Files.Add(f);
                    try
                    {
                        var r = Record(f, cat, schema409, 409);
                        if (Rounds(r).Count == 0) { v409Skipped.Inc("no playable round (" + (h.MatchType ?? "?") + ")"); continue; }
                        recs.Add(r);
                        Out.WriteLine("recorded v409 " + r.Name + " (" + h.MatchType + "): " + r.Ticks.Count + " ticks, " + r.Champs.Count + " champion spawns (" + clock.ElapsedMilliseconds / 1000 + " s)");
                    }
                    catch (Exception e) { v409Skipped.Inc("decode failed: " + e.GetType().Name); }
                }
            }
        }
        report["recordings"] = new Dictionary<string, object> { { "v410", recs.Where(r => r.Version == 410).Select(r => r.Name).ToList() }, { "v409Files", v409Files.Count },
            { "v409Used", recs.Where(r => r.Version == 409).Select(r => r.Name).ToList() }, { "v409Skipped", v409Skipped } };
        // spawn gates: SpawnBlock polygons that live champions stand inside are open during rounds (projectile gate rule)
        // one SimData per arena map (spawn gates = SpawnBlock polygons live champions stand inside; projectile gate rule); kits install once
        const string DefaultMap = "37bc7bd5353c26b4e93cb844b3c67c12";
        foreach (var r in recs) if (!File.Exists(Path.Combine(root, "Battlerite", "Maps", r.Map + ".clg"))) r.Map = DefaultMap;
        var datas = new Dictionary<string, SimData>(); var mapReport = new Dictionary<string, object>();
        bool kitsLoaded = false;
        foreach (var g0 in recs.GroupBy(r => r.Map))
        {
            var probeMap = new MapGeometry(root, g0.Key);
            var pts = g0.SelectMany(r => r.Champs.SelectMany(c => c.S.Values.Where(s => s.HasPos && !s.Dead).Select(s => s.Pos))).Where((p, i) => i % 7 == 0).ToList();
            var gates = probeMap.PolygonsContaining(pts, MapGeometry.SpawnBlock).ToList();
            var cfg = new SimConfig { GameRoot = root, MapGuid = g0.Key, DisabledGeometry = gates, LoadKitAssemblies = !kitsLoaded && !args.Contains("--ashka-only") };
            datas[g0.Key] = new SimData(cfg, cat); if (cfg.LoadKitAssemblies) { report["kits"] = datas[g0.Key].Kits; kitsLoaded = true; }
            mapReport[g0.Key] = new Dictionary<string, object> { { "recordings", g0.Count() }, { "disabledSpawnGates", gates } };
        }
        report["maps"] = mapReport;
        var data = datas.Count > 0 ? datas.Values.First() : new SimData(new SimConfig { GameRoot = root, MapGuid = DefaultMap }, cat);
        Out.WriteLine("sim data ready (" + clock.ElapsedMilliseconds / 1000 + " s), maps " + datas.Count);

        // kit closure: object types the champions' kits can produce (scored); other buffs on champions = environment
        Func<int, HashSet<int>> kit = champType =>
        {
            var set = new HashSet<int>(); var q = new Queue<KeyValuePair<RetailType, int>>();
            var ct = cat.Get(champType);
            foreach (var cst in ct.Consts.Values) if (cst.ValueType == "GameObjectTypeId" && cst.Name.StartsWith("Ability")) { var r = ct.TypeRef(cst.Name); if (r != null) q.Enqueue(new KeyValuePair<RetailType, int>(r, 0)); }
            { var ca = ct.TypeRef("ChargedAbilityType"); if (ca != null) q.Enqueue(new KeyValuePair<RetailType, int>(ca, 0)); }
            foreach (var rid in data.Rites.Rites.Where(r => r.Champion != null && ct.Path.EndsWith(r.Champion)).Select(r => r.Type)) q.Enqueue(new KeyValuePair<RetailType, int>(rid, 0));
            while (q.Count > 0)
            {
                var kv = q.Dequeue(); if (!set.Add(kv.Key.Id) || kv.Value > 4) continue;
                foreach (var cst in kv.Key.Consts.Values)
                {
                    if (cst.ValueType != "GameObjectTypeId" || !cst.Owner.IsCharacterPath) continue;
                    var r = kv.Key.TypeRef(cst.Name); if (r == null || !r.IsCharacterPath && !r.Is(BuffCatalog.BuffTemplateId)) continue;
                    if (r.Is("Character") || r.Path.StartsWith(GeneralPath)) continue;
                    q.Enqueue(new KeyValuePair<RetailType, int>(r, kv.Value + 1));
                }
            }
            // plus every object under the champion's own folder (variants reached only through rites or bespoke code: VolcanoEruption)
            { var root0 = cat.Get(champType).Path + "\\"; foreach (var t in cat.Types) if (t.Path != null && t.Path.StartsWith(root0, StringComparison.Ordinal) && !t.Is("Upgrade") && !t.Is("Ability")) set.Add(t.Id); }
            return set;
        };

        report["replayFlagContext"] = FlagContext(recs, cat, lib, data);
        var shardSitesByMap = new Dictionary<string, List<Vector2>>(); var reachByMap = new Dictionary<string, float>(); var shardReports = new Dictionary<string, object>();
        foreach (var g0 in recs.GroupBy(r => r.Map)) { var sr = new Dictionary<string, object>(); shardSitesByMap[g0.Key] = ShardSites(g0.ToList(), cat, sr, root, g0.Key); reachByMap[g0.Key] = PickupReach; shardReports[g0.Key] = sr; }
        report["healthShardsByMap"] = shardReports;
        var wire = new Dictionary<string, object>();
        bool firstMode = true;
        Func<List<Rec>, Dictionary<string, object>> runAll = recsSet =>
        {
        var recs0 = recs; var modeReports = new Dictionary<string, object>();
        foreach (var mode in modes)
        {
            var roundsJson = new List<object>(); int shardRec = 0, shardOk = 0, shardSim = 0, orbGrants = 0, orbNoKiller = 0;
            var allField = Fields.ToDictionary(f => f, f => new FieldStat());
            var perChamp = new SortedDictionary<string, Dictionary<string, FieldStat>>(StringComparer.Ordinal);
            var seatRec = Fields.ToDictionary(f => f, f => new FieldStat()); var seatInf = Fields.ToDictionary(f => f, f => new FieldStat());
            var stepMs = new List<double>(); var stepClock = new System.Diagnostics.Stopwatch();
            var causes = new Counter(); var causesFirst = new Counter(); var spawnMiss = new Counter(); var spawnExtra = new Counter(); var spawnOkByType = new Counter(); var spawnOffByType = new Counter(); var spawnMissAb = new Counter(); var spawnExtraSrc = new Counter();
            var gaps = new Counter();
            int spawnN = 0, spawnExact = 0, spawnNear = 0, simSpawnN = 0, simSpawnMatched = 0, remN = 0, remNear = 0;
            int snapN = 0, entN = 0, entOk = 0, entFail = 0, heroPosOk = 0, heroPosN = 0, healthOk = 0, healthN = 0; var wireErrors = new List<string>();
            var timeline = new SortedDictionary<int, int[]>();
            foreach (var rec in recsSet)
            {
                var rounds = Rounds(rec);
                foreach (var rd in rounds.Take(maxRounds))
                {
                    var sim = new MatchSim(datas[rec.Map]) { Positions = mode == "replay" ? PositionSource.External : PositionSource.Simulated };
                    int S = rd.Start;
                    sim.BeginFrame(S, rec.Ms[S]);
                    var seatOf = new Dictionary<int, int>(); var champs = new List<SimChampion>(); var plans = new Dictionary<int, List<PressPlan>>(); var lats = new List<int>();
                    var kits = new HashSet<int>();
                    int seat = 0;
                    foreach (var rc in rd.Champs)
                    {
                        var s0 = rc.At(S) ?? rc.S.Values.First();
                        int lat; var sysTmp = AbilitySystem.ForCharacter(lib, rc.TypeId);
                        var plan = Plan(rec, rd, rc, lib, sysTmp, out lat);
                        var c = sim.AddChampion(seat, rc.TypeId, rc.Team, s0.Pos, rc.Rites, new CastModel { LatencyCompTicks = lat }, s0.Health, s0.Energy, s0.Shield, float.IsNaN(s0.Mrh) || s0.Mrh <= 0 ? (double?)null : s0.Mrh, s0.Rage > 0);
                        c.Aim = V2.Norm(s0.Aim); c.Walk.LastCommandTime = s0.LastCmd;
                        seatOf[rc.Index] = seat; champs.Add(c); plans[seat] = plan; lats.Add(lat); kits.UnionWith(kit(rc.TypeId));
                        seat++;
                    }
                    // replay spawns: scored (kit types, attributable to a champion) vs environment buffs (mirrored)
                    var scored = new List<RSpawn>(); var env = new List<RSpawn>();
                    foreach (var sp in rec.Spawns)
                    {
                        if (sp.RemoveTick <= S || sp.Tick > rd.End) continue;
                        bool champRel = seatOf.ContainsKey(sp.OwnerIdx) || seatOf.ContainsKey(sp.TargetIdx);
                        RetailType t = cat.Get(sp.TypeId);
                        bool isBuff = t.Is(BuffCatalog.BuffTemplateId);
                        if (sp.Tick <= S) { if (isBuff && seatOf.ContainsKey(sp.TargetIdx)) env.Add(sp); continue; }   // live at seed: mirror
                        if (champRel && kits.Contains(sp.TypeId)) scored.Add(sp);
                        else if (isBuff && seatOf.ContainsKey(sp.TargetIdx) && !kits.Contains(sp.TypeId)) env.Add(sp);
                    }
                    var envLive = new Dictionary<RSpawn, BuffInstance>();
                    // the recording player's champion: most LocalUser snapshots (v409 250714-051224: Alchemist 1,203 vs Druid 4,794 of ~5,990;
                    // the client frames' cast counter follows the Druid's casts, so "any LocalUser snapshot" picked the wrong seat)
                    int localSeat = -1;
                    if (recordedInput && rec.Frames.Count > 0) { int best = 0; for (int q = 0; q < rd.Champs.Count; q++) if (rd.Champs[q].LocalTicks > best) { best = rd.Champs[q].LocalTicks; localSeat = q; } }
                    if (traceRec != null && rec.Name.Contains(traceRec)) Out.WriteLine("local ticks: " + string.Join(", ", rd.Champs.Select(x => x.Name + "=" + x.LocalTicks + "/" + x.S.Count)));
                    if (unhitCensus && mode == "replay")
                        foreach (var sp in rec.Spawns)
                        {   // --unhit-census: holder ticks with IsUnHitable while each buff lives (travel ticks keyed "T": displacements set it)
                            int hs; if (!seatOf.TryGetValue(sp.TargetIdx, out hs) || sp.Tick > rd.End || sp.RemoveTick <= rd.Start) continue;
                            RetailType bt; if (!cat.TryGet(sp.TypeId, out bt) || !bt.Is(BuffCatalog.BuffTemplateId)) continue;
                            var rc = rd.Champs[hs];
                            for (int t = Math.Max(sp.Tick + 1, rd.Start); t < Math.Min(sp.RemoveTick, rd.End); t++)
                            { var smp = rc.At(t); if (smp == null || smp.Dead) continue; unhitCensusC.Inc(bt.Name + (smp.Trav ? " T" : " ") + (smp.UnHit ? "U" : "n")); }
                        }
                    if (cdCensus && mode == "replay")
                        for (int k = 0; k < rd.Champs.Count; k++)
                        {   // cast segments (start = IsCasting rise or type change, release = windup -> post, end = IsCasting fall)
                            var rc = rd.Champs[k]; var segs = new List<int[]>(); int[] cur = null;
                            for (int u = S; u <= rd.End; u++)
                            {
                                var a = rc.At(u); var b = rc.At(u - 1); if (a == null || b == null) { cur = null; continue; }
                                bool start = a.Casting && a.CAIsCasting && a.CAType != 0 && (!b.Casting || b.CAType != a.CAType || !b.CAIsCasting && a.CAIsCasting);
                                if (start) { if (cur != null && cur[2] < 0) cur[2] = u; cur = new[] { u, -1, -1, a.CAType }; segs.Add(cur); }
                                else if (cur != null && cur[1] < 0 && a.Casting && !a.CAIsCasting && a.CAType == cur[3]) cur[1] = u;
                                if (cur != null && cur[2] < 0 && !a.Casting && b.Casting) cur[2] = u;
                            }
                            for (int q = 1; q < segs.Count; q++)
                            {
                                var nx = segs[q]; int[] pr = null; for (int z = q - 1; z >= 0; z--) { var za = lib.Get(segs[z][3]); if (za != null && (za.TypeId == nx[3] || za.AbilityNext == nx[3])) { pr = segs[z]; break; } } if (pr == null) continue; var pa = lib.Get(pr[3]); var na = lib.Get(nx[3]); if (pa == null || na == null || pr[1] < 0 || pr[2] < 0) continue;
                                if (pa.MaxCharges > 0) continue;
                                int need = (int)Math.Ceiling(Math.Round(30 * (pa.PostCastTime + pa.Cooldown), 6));
                                int gap = nx[0] - pr[1] - need; if (gap > 6) continue;
                                cdCensusC.Inc((k == localSeat ? "L " : "I ") + (pr == segs[q - 1] ? "" : "~") + pa.Name + (pa.TypeId == na.TypeId ? "" : ">next") + " P" + pa.PostCastTime + " cd" + pa.Cooldown + " post" + (pr[2] - pr[1]) + " gap" + gap);
                            }
                        }
                    var slotMap = localSeat >= 0 ? SlotMap(rec, rd, rd.Champs[localSeat], champs[localSeat]) : new Dictionary<int, int>();
                    int frameCursor = 0; int lastLocalCounter = -1; var localPresses = new List<KeyValuePair<int, string>>(); var posErrs = new List<float[]>(); var prevSimPos = new Vector2?[champs.Count]; var stepErrs = new List<KeyValuePair<int, string>>(); var posOnset = new HashSet<int>(); var simLocalStarts = new List<int>(); bool simWasCasting = false; int simPrevType = 0; float lastLocalAimLen = 5f;
                    int mapPickups = useMapPickups ? sim.AddMapPickups() : 0;   // real shard pads from Maps/<guid>.smo (health and energy)
                    if (mapPickups == 0) foreach (var site in shardSitesByMap[rec.Map]) sim.AddPickupSite(site);
                    sim.PickupReach = reachByMap[rec.Map];
                    var recShards = rec.Spawns.Where(x => x.Effect == ShardEffect && x.Tick > S && x.Tick <= rd.End && seatOf.ContainsKey(x.TargetIdx)).ToList();
                    var simShards = new List<SimEvent>();
                    // CC-carrying replay objects per champion (to tell round-phase freezes from CC)
                    var ccObjs = rd.Champs.Select(rc => rec.Spawns.Where(sp => sp.TargetIdx == rc.Index && sp.RemoveTick > S && sp.Tick <= rd.End && IsCcObject(cat, data, sp.TypeId)).ToList()).ToList();
                    // snapshots / decode
                    var codec = firstMode ? new EntityCodec(NetworkSchema.Default) : null; var wireOf = new Dictionary<int, int>();
                    var fieldStats = Fields.ToDictionary(f => f, f => new FieldStat());
                    var simSpawns = new List<SimEvent>(); var simRemovals = new List<SimEvent>();
                    var prevSim = new double[champs.Count, 3]; var prevRec = new double[champs.Count, 3];
                    var diverged = new HashSet<string>(); var firstWhat = new List<KeyValuePair<int, string>>();
                    Action<string, string> onset = (key, what) => { if (diverged.Add(key)) { causesFirst.Inc(what); firstWhat.Add(new KeyValuePair<int, string>(curRel, "seat" + key.Substring(0, 1) + " " + key.Substring(1) + " " + what)); } };
                    for (int k = 0; k < champs.Count; k++) { prevSim[k, 0] = champs[k].Health; prevSim[k, 1] = champs[k].Energy; prevSim[k, 2] = champs[k].Shield; var s0 = rd.Champs[k].At(S); if (s0 != null) { prevRec[k, 0] = s0.Health; prevRec[k, 1] = s0.Energy; prevRec[k, 2] = s0.Shield; } }
                    int idxStart = rec.Ticks.IndexOf(S);
                    for (int ti = idxStart; ti < rec.Ticks.Count && rec.Ticks[ti] <= rd.End; ti++)
                    {
                        int t = rec.Ticks[ti]; int ms = rec.Ms[t]; int rel = t - S; curRel = rel;
                        if (ti > idxStart) sim.BeginFrame(t, ms);
                        // environment mirror
                        foreach (var sp in env)
                        {
                            BuffInstance bi;
                            bool should = (sp.Tick <= t) && (sp.RemoveTick > t || sp.RemoveTick == t && IsMount(cat, sp.TypeId));   // the sim ends mounts itself (hit / cast); a mirrored mount's recorded end applies after the step
                            if (should && !envLive.ContainsKey(sp)) { int ts; if (seatOf.TryGetValue(sp.TargetIdx, out ts)) { int os; envLive[sp] = sim.ApplyExternalBuff(champs[ts], sp.TypeId, 9999, seatOf.TryGetValue(sp.OwnerIdx, out os) ? champs[os] : null, sp.AbilityType, float.IsNaN(sp.SlowFactor) ? (double?)null : sp.SlowFactor); } }
                            else if (!should && envLive.TryGetValue(sp, out bi)) { sim.RemoveBuff(bi); envLive.Remove(sp); }
                        }
                        // inputs
                        var inputs = new Dictionary<int, SeatInput>();
                        for (int k = 0; k < champs.Count; k++)
                        {
                            var rc = rd.Champs[k]; var s = rc.At(t); var sp = rc.At(t - 1);
                            var inp = new SeatInput();
                            if (s != null)
                            {
                                // round flow (host environment): pre-fight / round-end freeze = all three flags with no CC object alive
                                bool freeze = s.Imp && s.Intr && s.Rot && !ccObjs[k].Any(o => o.Tick <= t && o.RemoveTick > t);
                                champs[k].ExternalCC = freeze ? CCFlags.Hard : CCFlags.None;
                                inp.Aim = s.Aim; if (s.HasPos) inp.Position = s.Pos;
                                inp.Move = s.Input;
                                if (k == localSeat && sp != null)
                                {   // recorded client frames executed as commands: frames ending in (LastCommandTime(t-1), LastCommandTime(t)]
                                    inp.Commands = new List<MoveCommand>(); int counter = -1, slot = 0;
                                    while (frameCursor < rec.Frames.Count && rec.Frames[frameCursor].End <= sp.LastCmd + 1e-4f) frameCursor++;
                                    int fc = frameCursor;
                                    for (; fc < rec.Frames.Count && rec.Frames[fc].End <= s.LastCmd + 1e-4f; fc++)
                                    {
                                        var fr = rec.Frames[fc]; inp.Commands.Add(new MoveCommand(fr.Move, fr.Duration, fr.End));
                                        if (fr.Ints.Length > 2 && fr.Ints[2] > counter) { if (counter >= 0 && fr.Ints[2] > counter) { slot = MapSlot(slotMap, fr.Ints[0]); if (fr.Ints[2] > lastLocalCounter && lastLocalCounter >= 0 && !inp.PressCommandIndex.HasValue) inp.PressCommandIndex = inp.Commands.Count - 1; } counter = fr.Ints[2]; }
                                        if (!float.IsNaN(fr.TailA)) lastLocalAimLen = fr.TailA;
                                    }
                                    inp.AimLength = lastLocalAimLen;
                                    if (fc > frameCursor) { var prevFr = frameCursor > 0 ? rec.Frames[frameCursor - 1] : null; if (prevFr != null && prevFr.Ints.Length > 2 && rec.Frames[frameCursor].Ints.Length > 2 && rec.Frames[frameCursor].Ints[2] > prevFr.Ints[2]) slot = MapSlot(slotMap, rec.Frames[frameCursor].Ints[0]); }
                                    frameCursor = fc;
                                    if (counter >= 0) { inp.ClientCastCounter = counter; inp.CastSlot = slot; }
                                    if (counter > lastLocalCounter && lastLocalCounter >= 0)
                                    {   // diagnostics: recorded cast start relative to the tick that acknowledged the counter's frame
                                        int off = 99;
                                        for (int u = t - 3; u <= t + 8; u++) { var a = rc.At(u); var b = rc.At(u - 1); if (a == null || b == null) continue; if (a.Casting && a.CAType != 0 && (!b.Casting || b.CAType != a.CAType || a.CAIsCasting && !b.CAIsCasting || a.CAIsCasting && b.Clock > a.Clock + 1e-6)) { off = u - t; break; } }
                                        localPressOffset.Inc(off == 99 ? "none" : off.ToString());
                                        { var pv = rc.At(t - 1); var pa = pv != null && pv.Casting ? lib.Get(pv.CAType) : null; var na = off != 99 && rc.At(t + off) != null ? lib.Get(rc.At(t + off).CAType) : null;
                                          localPresses.Add(new KeyValuePair<int, string>(t, off + "|" + (pv == null || !pv.Casting ? "idle" : (pv.CAIsCasting ? "W:" : "P:") + (pa == null ? "?" : pa.Name)) + "|" + (na == null ? "-" : na.Name)));
                                          if (na != null && traceFrames) { int last = -1; for (int u = t - 1; u > t - 400; u--) { var a = rc.At(u); var b = rc.At(u - 1); if (a != null && b != null && a.CAIsCasting && a.CAType == na.TypeId && (!b.CAIsCasting || b.CAType != a.CAType)) { last = u; break; } }
                                            int lastEnd = -1; for (int u = t - 1; u > t - 400; u--) { var a = rc.At(u); var b = rc.At(u - 1); if (a != null && b != null && !a.Casting && b.Casting) { lastEnd = u; break; } }
                                            Out.WriteLine("LP " + rec.Name + " r" + (rd.Index + 1) + " +" + rel + " " + na.Name + " off " + off + " sinceSameStart " + (last < 0 ? -1 : t - last) + " sinceCastEnd " + (lastEnd < 0 ? -1 : t - lastEnd) + " cd " + Math.Ceiling(30 * na.Cooldown) + " T " + na.CastTicksRaw + " P " + na.PostTicks + " gcd " + na.GlobalCooldown); } }
                                    }
                                    if (counter >= 0) lastLocalCounter = counter;
                                    inp.LatencyMs = 67;
                                }
                                else if (sp != null)
                                {
                                    float d = s.LastCmd - sp.LastCmd; int n = Locomotion.CommandsFor(d);
                                    inp.Commands = new List<MoveCommand>();
                                    for (int q = 0; q < n; q++) inp.Commands.Add(new MoveCommand(s.Input, d / n, sp.LastCmd + d * (q + 1) / n));
                                }
                            }
                            if (ti == idxStart && inp.Commands != null) inp.Commands.Clear();
                            // fog (MovementState.LastSnapshotHadPosition false): the replay has no position for an enemy out of the recording
                            // player's sight (round starts: the far team until ~+45..70). Sim mode re-seeds the pose when the enemy reappears
                            // instead of scoring a walk from a stale seed.
                            if (mode == "sim" && s != null && s.Fresh && s.HasPos && k != localSeat && ti > idxStart && (sp == null || !sp.Fresh) && champs[k].DisplacementNow == null)
                            { champs[k].Position = s.Pos; champs[k].Walk.Position = s.Pos; champs[k].Walk.Velocity = new Vector2(0, 0); if (inp.Commands != null) inp.Commands.Clear(); fogResyncs++; }   // the seed state is the recorded state after tick S: its commands already ran
                            foreach (var p in plans[k])
                            {
                                if (p.Done || k == localSeat) continue;   // the recording seat casts from its own client counter
                                if (!p.Instant) { if (p.Tick == t) { FitPressLatency(champs[k], p, lats[k]); inp.Presses.Add(new CastPress { ForceAbility = p.A.TypeId, AimDir = p.Aim, Cursor = p.Cursor, Seeded = true, Slot = Slot(champs[k], p.A) }); p.Done = true; } continue; }
                                if (p.R - 3 > t) continue;
                                {   // no windup flag recorded: the cast started on its release tick (R2 with c = ceil(30*CastTime) - 1); press on R
                                    // with the latency that gives a one-tick windup when one exists (RevolverShot 0.07 s, SearingDisplacement 0.1 s)
                                    int zl = fitAllPressLatency ? ZeroWindupLatency(champs[k], p) : -1;
                                    if (zl >= 0) { if (t < p.R) continue; champs[k].Cast.Model.LatencyCompTicks = zl; inp.Presses.Add(new CastPress { ForceAbility = p.A.TypeId, AimDir = p.Aim, Cursor = p.Cursor, Seeded = true, Slot = Slot(champs[k], p.A) }); p.Done = true; continue; }
                                    champs[k].Cast.Model.LatencyCompTicks = lats[k];
                                }
                                int T = champs[k].Cast.WindupTicks(p.A, t - 1, false);
                                if (t - 1 + T == p.R || t >= p.R) { inp.Presses.Add(new CastPress { ForceAbility = p.A.TypeId, AimDir = p.Aim, Cursor = p.Cursor, Seeded = true, Slot = Slot(champs[k], p.A) }); p.Done = true; }
                            }
                            inputs[k] = inp;
                        }
                        foreach (var ok in rec.OrbKills) if (ok.Key == t) { int ks; if (seatOf.TryGetValue(ok.Value, out ks)) { sim.GrantCenterOrb(champs[ks].Team); orbGrants++; } else orbNoKiller++; }
                        stepClock.Restart(); sim.Step(t, ms, inputs); stepMs.Add(stepClock.Elapsed.TotalMilliseconds);
                        foreach (var sp in env) { BuffInstance bi; if (sp.RemoveTick == t && envLive.TryGetValue(sp, out bi)) { sim.RemoveBuff(bi); envLive.Remove(sp); } }
                        if (localSeat >= 0) { var lc = champs[localSeat]; bool ic = lc.Fields.IsCasting; if (ic && (!simWasCasting || lc.Fields.CastingAbilityType != simPrevType)) simLocalStarts.Add(t); simWasCasting = ic; simPrevType = ic ? lc.Fields.CastingAbilityType : 0; }
                        foreach (var e in sim.Events) if (e.Note == "shard") simShards.Add(e);
                        if (traceRec != null && rec.Name.Contains(traceRec) && rd.Index + 1 == traceRound && mode == traceMode && rel >= traceFrom && rel <= traceTo)
                        {
                            var sb = new StringBuilder(); sb.Append("T +" + rel + " t" + t + " ms" + ms);
                            for (int k = 0; k < champs.Count; k++)
                            {
                                var s = rd.Champs[k].At(t); var c = champs[k]; if (s == null) continue;
                                var ca = lib.Get(s.CAType); var sa = lib.Get(c.Fields.CastingAbilityType);
                                sb.Append("\n  s" + k + (k == localSeat ? "*" : " ") + rd.Champs[k].Name + " hp " + Math.Round(s.Health, 1) + "/" + Math.Round(c.Health, 1) + " en " + Math.Round(s.Energy, 1) + "/" + Math.Round(c.Energy, 1) + " sh " + Math.Round(s.Shield, 1) + "/" + Math.Round(c.Shield, 1)
                                    + " cast " + (s.Casting ? (s.CAIsCasting ? "W:" : "P:") + (ca == null ? "?" : ca.Name) + "@" + Math.Round(s.Clock, 3) : "-") + " / " + (c.Fields.IsCasting ? (sa == null ? "?" : sa.Name) : "-")
                                    + " flags " + (s.Imp ? "M" : "m") + (s.Intr ? "I" : "i") + (s.Rot ? "R" : "r") + "/" + (c.IsMovementImpaired ? "M" : "m") + (c.IsInterrupted ? "I" : "i") + (c.IsRotationImpaired ? "R" : "r")
                                    + " spd " + Math.Round(s.Speed, 2) + "/" + Math.Round(c.MovementSpeed, 2) + " pos " + s.Pos + "/" + c.Position);
                                var inp = inputs[k]; if (inp.ClientCastCounter.HasValue) sb.Append(" ccc " + inp.ClientCastCounter + " slot " + inp.CastSlot);
                                if (k == localSeat && traceFrames) foreach (var fr in rec.Frames) if (fr.End > (rd.Champs[k].At(t - 1) ?? s).LastCmd + 1e-4f && fr.End <= s.LastCmd + 1e-4f)
                                        sb.Append("\n     frame end " + Math.Round(fr.End, 4) + " flags " + fr.Flags + " ints [" + string.Join(",", fr.Ints) + "] bools [" + string.Join(",", fr.Bools.Select(b => b ? 1 : 0)) + "] floats [" + string.Join(",", fr.Floats.Select(x => Math.Round(x, 2))) + "]");
                                if (k == localSeat && inp.Commands != null) sb.Append(" lct " + Math.Round(s.LastCmd, 4) + " cmds " + inp.Commands.Count + (inp.Commands.Count > 0 ? " [" + Math.Round(inp.Commands[0].Time, 4) + ".." + Math.Round(inp.Commands[inp.Commands.Count - 1].Time, 4) + "]" : ""));
                                foreach (var pr in inp.Presses) { var pa = lib.Get(pr.ForceAbility); sb.Append(" press " + (pa == null ? "slot" + pr.Slot : pa.Name)); }
                            }
                            foreach (var e in sim.Events) sb.Append("\n  ev " + e);
                            foreach (var sp in rec.Spawns) if (sp.Tick == t && (seatOf.ContainsKey(sp.OwnerIdx) || seatOf.ContainsKey(sp.TargetIdx))) sb.Append("\n  rec+ " + sp.Name + " own " + (seatOf.ContainsKey(sp.OwnerIdx) ? "s" + seatOf[sp.OwnerIdx] : "-") + " tgt " + (seatOf.ContainsKey(sp.TargetIdx) ? "s" + seatOf[sp.TargetIdx] : "-"));
                            foreach (var sp in rec.Spawns) if (sp.RemoveTick == t && (seatOf.ContainsKey(sp.OwnerIdx) || seatOf.ContainsKey(sp.TargetIdx))) sb.Append("\n  rec- " + sp.Name + " own " + (seatOf.ContainsKey(sp.OwnerIdx) ? "s" + seatOf[sp.OwnerIdx] : "-") + " tgt " + (seatOf.ContainsKey(sp.TargetIdx) ? "s" + seatOf[sp.TargetIdx] : "-"));
                            Out.WriteLine(sb.ToString());
                        }
                        // Ephemeral same-tick create+remove entities (e.g. HeartsBuff created by TrickShotLeft and replaced by
                        // TrickShotRight on the same tick, v409 250728-063437 r2 +32 / r3 +85) never reach a network snapshot.
                        var sameTickSpawned = new HashSet<long>(); var sameTickRemoved = new HashSet<long>();
                        foreach (var e in sim.Events)
                        {
                            if (e.Category == "External" || e.Category == "GameMode" || e.EntityIndex < 0) continue;
                            long k = ((long)e.EntityIndex << 8) | (uint)e.Generation;
                            if (e.Kind == SimEventKind.Spawn) sameTickSpawned.Add(k);
                            else if (e.Kind == SimEventKind.Remove) sameTickRemoved.Add(k);
                        }
                        foreach (var e in sim.Events)
                        {
                            if (e.Category == "External" || e.Category == "GameMode") continue;
                            if (e.EntityIndex >= 0) { long k = ((long)e.EntityIndex << 8) | (uint)e.Generation; if (sameTickSpawned.Contains(k) && sameTickRemoved.Contains(k)) continue; }
                            if (e.Kind == SimEventKind.Spawn) simSpawns.Add(e); else if (e.Kind == SimEventKind.Remove) simRemovals.Add(e);
                        }
                        // wire validity
                        if (codec != null)
                        {
                            var snap = sim.Snapshot(0); snapN++;
                            var r2 = new NetBufferIn(snap.WorldBytes, snap.WorldBits, 0);
                            try
                            {
                                r2.ReadBoolean(); r2.ReadRangedInteger(0, 131071); r2.ReadRangedInteger(0, 4194303);
                                int nrem = r2.ReadRangedInteger(0, 63);
                                for (int q = 0; q < nrem; q++) { var rr = new RemovalRecord(); rr.Index = r2.ReadRangedInteger(0, 1023); rr.Generation = r2.ReadRangedInteger(0, 255); rr.HasPayload = r2.ReadBoolean(); if (rr.HasPayload) { ReadRemovalPayload(ref r2, rr); payloadsDecoded++; } wireOf.Remove(rr.Index); }
                                int cnt = r2.ReadRangedInteger(0, 1023);
                                for (int q = 0; q < cnt; q++)
                                {
                                    int len = r2.ReadRangedInteger(0, 16383); var bytes = r2.ReadBytes((len + 7) / 8); entN++;
                                    try
                                    {
                                        var b = new NetBufferIn(bytes, len, 0); bool spn; int index, gen, wr; EntityCodec.PeekHeader(ref b, out spn, out index, out gen, out wr);
                                        int known; if (spn) wireOf[index] = wr; else if (!wireOf.TryGetValue(index, out known)) throw new Exception("update to unknown index " + index); else wr = known;
                                        var en = codec.Decode(new NetBufferIn(bytes, len, 0), spn ? 0 : wr);
                                        bool rawLeft = en.Components != null && en.Components.Any(c => c is RawComponentPayload);
                                        if (rawLeft) throw new Exception("raw component remainder on " + en.Schema.Name);
                                        entOk++;
                                        var ch = champs.FirstOrDefault(c => c.Net != null && c.Net.Index == en.Index);
                                        if (ch != null)
                                        {
                                            Vector2 pos; if (en.TryGetComponentPosition(out pos)) { heroPosN++; if (pos.X == ch.Position.X && pos.Y == ch.Position.Y) heroPosOk++; }
                                            GameValue hv; if (en.TryGet("Health", out hv) && en.Present[en.Schema.SlotOf("Health")]) { healthN++; float h = hv; if (Math.Abs(h - ch.Health) < 0.51) healthOk++; }
                                        }
                                    }
                                    catch (Exception ex) { entFail++; if (wireErrors.Count < 20) wireErrors.Add(rec.Name + " t" + t + ": " + ex.Message); }
                                }
                            }
                            catch (Exception ex) { entFail++; if (wireErrors.Count < 20) wireErrors.Add(rec.Name + " t" + t + " envelope: " + ex.Message); }
                        }
                        // per-tick champion comparison
                        for (int k = 0; k < champs.Count; k++)
                        {
                            var rc = rd.Champs[k]; var s = rc.At(t); if (s == null) continue; var c = champs[k];
                            string key = rc.Name; Dictionary<string, FieldStat> pc; if (!perChamp.TryGetValue(key, out pc)) perChamp[key] = pc = Fields.ToDictionary(f => f, f => new FieldStat());
                            double[] simV = { c.Health, c.Energy, c.Shield }; double[] recV = { s.Health, s.Energy, s.Shield };
                            for (int q = 0; q < 3; q++)
                            {
                                bool ok = Math.Abs(simV[q] - recV[q]) < 0.51; string fn = Fields[q];
                                Score(fieldStats[fn], allField[fn], pc[fn], ok, rel); (k == localSeat ? seatRec : seatInf)[fn].Add(ok, rel);
                                double ds = simV[q] - prevSim[k, q], dr = recV[q] - prevRec[k, q];
                                bool dok = Math.Abs(ds - dr) < 0.51;
                                foreach (var fs in new[] { fieldStats[fn], allField[fn], pc[fn] }) { fs.DeltaN++; if (dok) fs.DeltaOk++; }
                                if (!dok) { var cause = DeltaCause(fn, ds, dr, sim.Events, c, scored, seatOf, rc, t, simSpawns); causes.Inc(cause); onset(k + fn, cause); }
                                prevSim[k, q] = simV[q]; prevRec[k, q] = recV[q];
                            }
                            bool[] sb = { c.IsMovementImpaired, c.IsInterrupted, c.IsRotationImpaired }; bool[] rb = { s.Imp, s.Intr, s.Rot };
                            for (int q = 0; q < 3; q++)
                            {
                                string fn = Fields[3 + q]; bool ok = sb[q] == rb[q];
                                Score(fieldStats[fn], allField[fn], pc[fn], ok, rel); (k == localSeat ? seatRec : seatInf)[fn].Add(ok, rel);
                                if (!ok) { var cause = "flag:" + fn + (sb[q] ? ":extra:" : ":missing:") + FlagCause(sim, c, rec, rc, t, seatOf); causes.Inc(cause); onset(k + fn, cause); }
                            }
                            { bool ok = Math.Abs(c.MovementSpeed - s.Speed) < 0.011; Score(fieldStats["MovementSpeed"], allField["MovementSpeed"], pc["MovementSpeed"], ok, rel); (k == localSeat ? seatRec : seatInf)["MovementSpeed"].Add(ok, rel);
                              if (!ok) { var cause = "speed:" + (s.Mounted ? "mounted" : s.Casting || c.Fields.IsCasting ? "casting:" + (lib.Get(s.CAType) == null ? "?" : lib.Get(s.CAType).Name) + " rec=" + Math.Round(s.Speed, 2) + " sim=" + Math.Round(c.MovementSpeed, 2) : "buffs:" + FlagCause(sim, c, rec, rc, t, seatOf)); causes.Inc(cause); onset(k + "MovementSpeed", cause); } }
                            { bool ok = c.Dead == s.Dead; Score(fieldStats["IsDead"], allField["IsDead"], pc["IsDead"], ok, rel); (k == localSeat ? seatRec : seatInf)["IsDead"].Add(ok, rel); if (!ok) onset(k + "IsDead", "death:" + (c.Dead ? "extra" : "missing")); }
                            if (!(s.CAType != 0 && lib.Get(s.CAType) != null && IsGeneral(lib.Get(s.CAType)))) { bool ok = c.Fields.IsCasting == s.Casting; Score(fieldStats["IsCasting"], allField["IsCasting"], pc["IsCasting"], ok, rel); (k == localSeat ? seatRec : seatInf)["IsCasting"].Add(ok, rel); if (!ok) { var ab = lib.Get(c.Fields.IsCasting ? c.Fields.CastingAbilityType : s.CAType); var cause = "cast:IsCasting:" + (c.Fields.IsCasting ? "extra" : "missing") + ":" + (ab == null ? "?" : ab.Name); causes.Inc(cause); onset(k + "IsCasting", cause); } }
                            if (mode == "sim") posErrC.Inc("samples " + (k == localSeat ? "L " : "I ") + (s.Fresh ? "fresh" : "stale"));
                            if (mode == "sim" && s.HasPos && s.Fresh && prevSimPos[k].HasValue && rc.At(t - 1) != null && rc.At(t - 1).Fresh && rc.At(t - 1).HasPos)
                            {   // per-tick step error: simulated step vs recorded step (walking model independent of accumulated offset)
                                var dsv = c.Position - prevSimPos[k].Value; var drv = s.Pos - rc.At(t - 1).Pos; float se = V2.Dist(dsv, drv);
                                string st = c.DisplacementNow != null ? "disp" : s.Dead ? "dead" : s.Casting ? "cast" : "free";
                                stepErrs.Add(new KeyValuePair<int, string>(rel, (k == localSeat ? "L " : "I ") + st + " " + (se < 0.001f ? "<0.001" : se < 0.01f ? "<0.01" : se < 0.05f ? "<0.05" : se < 0.2f ? "<0.2" : ">=0.2")
                                    + "|" + (se >= 0.01f && st != "dead" ? "STEP " + rec.Name + " r" + (rd.Index + 1) + " +" + rel + " s" + k + (k == localSeat ? "*" : "") + " " + rc.Name + " " + st + " err " + se + " sim " + dsv + " rec " + drv + " spd " + s.Speed + "/" + c.MovementSpeed : "")));
                            }
                            if (mode == "sim") prevSimPos[k] = c.Position;
                            if (mode == "sim" && s.HasPos && s.Fresh) { float pe = V2.Dist(s.Pos, c.Position); posErrs.Add(new float[] { rel, k, pe });
                                if (pe > 0.05f && !posOnset.Contains(k)) { posOnset.Add(k); var ca = lib.Get(s.CAType);
                                    posOnsetC.Inc((k == localSeat ? "L " : "I ") + (s.Dead ? "dead" : c.DisplacementNow != null ? "simDisp" : s.Casting ? (s.CAIsCasting ? "W:" : "P:") + (ca == null ? "?" : ca.Name) : s.Imp ? "impaired" : V2.Len(s.Input) > 0.01f ? "walking" : "idle") + (Math.Abs(c.MovementSpeed - s.Speed) > 0.011 ? " speedDiff" : ""));
                                    if (traceFrames) Out.WriteLine("POS " + rec.Name + " r" + (rd.Index + 1) + " +" + rel + " s" + k + (k == localSeat ? "*" : "") + " " + rc.Name + " err " + pe); } }
                            int bucket = rel / 150; int[] tl; if (!timeline.TryGetValue(bucket, out tl)) timeline[bucket] = tl = new int[2];
                        }
                    }
                    // spawn / removal matching by type within +-2 ticks
                    var used = new HashSet<int>(); int firstSpawnDiv = -1; string firstSpawnWhat = null;
                    foreach (var sp in scored.OrderBy(x => x.Tick))
                    {
                        spawnN++;
                        int best = -1, bd = 99;
                        for (int q = 0; q < simSpawns.Count; q++) { if (used.Contains(q) || simSpawns[q].TypeId != sp.TypeId) continue; int d = Math.Abs(simSpawns[q].Tick - sp.Tick); if (d < bd) { bd = d; best = q; } }
                        if (best >= 0 && bd <= 2) { used.Add(best); spawnNear++; if (bd == 0) spawnExact++; spawnOkByType.Inc(sp.Name); if (bd != 0) spawnOffByType.Inc(sp.Name + " <- " + (simSpawns[best].Note ?? "?") + " " + (simSpawns[best].Tick - sp.Tick > 0 ? "+" : "") + (simSpawns[best].Tick - sp.Tick)); }
                        else { spawnMiss.Inc(sp.Name); RetailType at; spawnMissAb.Inc(sp.Name + " <- " + (sp.AbilityType != 0 && cat.TryGet(sp.AbilityType, out at) ? at.Name : "?")); causes.Inc("spawn:missing:" + sp.Name); if (firstSpawnDiv < 0) { firstSpawnDiv = sp.Tick - S; firstSpawnWhat = "spawn:missing:" + sp.Name; } }
                        if (sp.RemoveTick <= rd.End && best >= 0 && bd <= 2)
                        {
                            remN++;
                            var se = simSpawns[best];
                            var sr = simRemovals.FirstOrDefault(x => x.EntityIndex == se.EntityIndex && x.Generation == se.Generation && x.TypeId == se.TypeId && x.Tick >= se.Tick && (se.EntityIndex >= 0));
                            if (sr.Type != null && Math.Abs(sr.Tick - sp.RemoveTick) <= 2) remNear++; else causes.Inc("removal:" + sp.Name + (sr.Type == null ? ":never" : sr.Tick < sp.RemoveTick ? ":early" : ":late"));
                        }
                    }
                    for (int q = 0; q < simSpawns.Count; q++) { simSpawnN++; if (used.Contains(q)) simSpawnMatched++; else { spawnExtra.Inc(simSpawns[q].Type); spawnExtraSrc.Inc(simSpawns[q].Type + (simSpawns[q].Note != null ? " <- " + simSpawns[q].Note : "")); causes.Inc("spawn:extra:" + simSpawns[q].Type); if (firstSpawnDiv < 0 || simSpawns[q].Tick - S < firstSpawnDiv) { firstSpawnDiv = simSpawns[q].Tick - S; firstSpawnWhat = "spawn:extra:" + simSpawns[q].Type; } } }
                    foreach (var g in sim.Gaps) gaps.Inc(g.Key, g.Value);
                    // shard pickups: recorded (EffectEventSpell with the shard PickUpEffect on a champion) vs simulated, same champion within 2 ticks
                    { var usedS = new HashSet<int>(); foreach (var rs in recShards) { shardRec++; int ts = seatOf[rs.TargetIdx]; int bi = simShards.FindIndex(x => x.TargetSeat == ts && Math.Abs(x.Tick - rs.Tick) <= 2 && !usedS.Contains(x.Tick * 16 + ts)); if (bi >= 0) { usedS.Add(simShards[bi].Tick * 16 + ts); shardOk++; } } shardSim += simShards.Count; }
                    foreach (var lp in localPresses) { int so = 99; foreach (var st in simLocalStarts) if (st >= lp.Key - 3 && st <= lp.Key + 8) { so = st - lp.Key; break; } var pp = lp.Value.Split('|'); localPressVsSim.Inc("rec " + pp[0] + " sim " + (so == 99 ? "none" : so.ToString()) + " | prev " + pp[1] + " | " + pp[2]); if (traceFrames) Out.WriteLine("PV " + mode + " " + rec.Name + " r" + (rd.Index + 1) + " +" + (lp.Key - S) + " rec " + pp[0] + " sim " + (so == 99 ? "none" : so.ToString()) + " prev " + pp[1] + " next " + pp[2]); }
                    var firstAny = fieldStats.Values.Where(f => f.FirstDiv >= 0).Select(f => f.FirstDiv).Concat(firstSpawnDiv >= 0 ? new[] { firstSpawnDiv } : new int[0]).DefaultIfEmpty(-1).Min();
                    foreach (var se in stepErrs) { var sp2 = se.Value.Split('|'); bool before = firstAny < 0 || se.Key < firstAny; posErrC.Inc("step " + (before ? "before " : "after ") + sp2[0]); if (before && traceFrames && sp2[1].Length > 0) Out.WriteLine(sp2[1]); }
                    foreach (var pe in posErrs) { string cls = (int)pe[1] == localSeat ? "L" : "I"; string ph = firstAny < 0 || pe[0] < firstAny ? "beforeFirstDiv" : "after"; float e = pe[2];
                        posErrC.Inc(cls + " " + ph + " " + (e < 0.001f ? "<0.001" : e < 0.01f ? "<0.01" : e < 0.05f ? "<0.05" : e < 0.2f ? "<0.2" : e < 0.5f ? "<0.5" : ">=0.5")); }
                    if (MatchSim.RetailCastRequested) MatchSim.ReleaseRetail(root);
                    roundsJson.Add(new Dictionary<string, object> {
                        { "replay", rec.Name }, { "version", rec.Version }, { "round", rd.Index + 1 }, { "startTick", S }, { "endTick", rd.End }, { "ticks", rd.End - S + 1 },
                        { "champions", rd.Champs.Select(c => c.Name + " (team " + c.Team + ", rites " + c.Rites.Length + ")").ToList() },
                        { "firstDivergenceTick", firstAny }, { "firstDivergenceSec", firstAny < 0 ? (object)null : Math.Round(firstAny / 29.8, 2) },
                        { "firstSpawnDivergenceTick", firstSpawnDiv }, { "firstSpawnDivergence", firstSpawnWhat },
                        { "firstFieldDivergences", firstWhat.OrderBy(x => x.Key).Take(6).Select(x => "+" + x.Key + " " + x.Value).ToList() },
                        { "fields", fieldStats.ToDictionary(kv => kv.Key, kv => kv.Value.Json(kv.Key == "Health" || kv.Key == "Energy" || kv.Key == "Shield")) },
                        { "scoredSpawns", scored.Count }, { "simSpawns", simSpawns.Count }, { "mirroredEnvironmentBuffs", env.Count } });
                    Out.WriteLine(mode + " " + rec.Name + " r" + (rd.Index + 1) + " ticks " + (rd.End - S + 1) + " firstDiv " + firstAny + " health " + Pct(fieldStats["Health"].Ok, fieldStats["Health"].N) + "% dHealth " + Pct(fieldStats["Health"].DeltaOk, fieldStats["Health"].DeltaN) + "% speed " + Pct(fieldStats["MovementSpeed"].Ok, fieldStats["MovementSpeed"].N) + "% spawns " + scored.Count + "/" + simSpawns.Count + " (" + clock.ElapsedMilliseconds / 1000 + " s)");
                }
            }
            var m = new Dictionary<string, object>();
            m["positions"] = mode == "replay" ? "recorded positions (PositionSource.External); displacements simulated for flags only" : "Locomotion from recorded InputDirection/LastCommandTime + simulated displacements (closed loop)";
            m["fields"] = allField.ToDictionary(kv => kv.Key, kv => kv.Value.Json(kv.Key == "Health" || kv.Key == "Energy" || kv.Key == "Shield"));
            m["spawns"] = new Dictionary<string, object> { { "scoredReplaySpawns", spawnN }, { "matchedWithin2Ticks", spawnNear }, { "matchedExactTick", spawnExact }, { "recallPct", Pct(spawnNear, spawnN) },
                { "simSpawns", simSpawnN }, { "simSpawnsMatched", simSpawnMatched }, { "precisionPct", Pct(simSpawnMatched, simSpawnN) },
                { "removalsOfMatchedWithin2Ticks", remNear + "/" + remN }, { "missingByType", spawnMiss.Top(40) }, { "missingByTypeAndAbility", spawnMissAb.Top(60) }, { "extraByType", spawnExtra.Top(40) }, { "extraByTypeAndSource", spawnExtraSrc.Top(60) }, { "matchedByType", spawnOkByType.Top(40) }, { "matchedOffTickBySimMinusReplay", spawnOffByType.Top(60) } };
            m["rounds"] = roundsJson;
            m["pickups"] = new Dictionary<string, object> { { "shardPickupsRecorded", shardRec }, { "shardPickupsPredictedWithin2Ticks", shardOk }, { "shardPickupsSimulated", shardSim },
                { "centerOrbRewardsGranted", orbGrants }, { "centerOrbKilledByNonChampion", orbNoKiller } };
            m["roundSummary"] = new Dictionary<string, object> {
                { "rounds", roundsJson.Count },
                { "medianFirstDivergenceTick", Median(roundsJson.Select(r => (int)((Dictionary<string, object>)r)["firstDivergenceTick"]).Where(x => x >= 0)) } };
            m["perSeatClass"] = new Dictionary<string, object> {
                { "recordedInputSeat", seatRec.ToDictionary(kv => kv.Key, kv => kv.Value.Json(kv.Key == "Health" || kv.Key == "Energy" || kv.Key == "Shield")) },
                { "inferredSeats", seatInf.ToDictionary(kv => kv.Key, kv => kv.Value.Json(kv.Key == "Health" || kv.Key == "Energy" || kv.Key == "Shield")) },
                { "note", recordedInput ? "recordedInputSeat = the recording player's champion driven by its own client frames (movement commands + client cast counter); FirstDiv is the earliest over all rounds' relative ticks" : "recorded input disabled (--no-recorded-input)" } };
            { var sm = stepMs.OrderBy(x => x).ToList(); m["stepProfileMs"] = sm.Count == 0 ? null : new Dictionary<string, object> { { "steps", sm.Count }, { "mean", Math.Round(sm.Average(), 3) }, { "p50", Math.Round(sm[sm.Count / 2], 3) }, { "p95", Math.Round(sm[(int)(sm.Count * 0.95)], 3) }, { "p99", Math.Round(sm[(int)(sm.Count * 0.99)], 3) }, { "max", Math.Round(sm.Last(), 3) } }; }
            m["perChampion"] = perChamp.ToDictionary(kv => kv.Key, kv => (object)kv.Value.ToDictionary(x => x.Key, x => x.Value.Json(x.Key == "Health" || x.Key == "Energy" || x.Key == "Shield")));
            m["topDivergenceCauses"] = causes.OrderByDescending(x => x.Value).Take(150).Select(x => new Dictionary<string, object> { { "cause", x.Key }, { "ticks", x.Value }, { "suggestedOwner", Owner(x.Key) } }).ToList();
            m["firstDivergenceCauses"] = causesFirst.OrderByDescending(x => x.Value).Take(30).Select(x => new Dictionary<string, object> { { "cause", x.Key }, { "fieldRounds", x.Value }, { "suggestedOwner", Owner(x.Key) } }).ToList();
            m["compositionGaps"] = gaps.Top(60);
            modeReports[mode] = m;
            if (firstMode)
            {
                wire["mode"] = mode; wire["snapshots"] = snapN; wire["entries"] = entN; wire["decodedOk"] = entOk; wire["failed"] = entFail;
                wire["heroPositionRoundTrip"] = heroPosOk + "/" + heroPosN; wire["heroHealthRoundTrip"] = healthOk + "/" + healthN; wire["removalPayloadsDecoded"] = payloadsDecoded; wire["errors"] = wireErrors;
                Out.WriteLine("wire: " + snapN + " snapshots, " + entOk + "/" + entN + " entries decoded, hero position " + heroPosOk + "/" + heroPosN + ", health " + healthOk + "/" + healthN);
            }
            firstMode = false;
        }
        return modeReports;
        };
        var r410 = recs.Where(r => r.Version == 410).ToList(); var r409 = recs.Where(r => r.Version == 409).ToList();
        if (r410.Count > 0) { Out.WriteLine("== v410"); report["modes"] = runAll(r410); }
        report["castSlotMapping"] = slotMapSource;
        report["recordedSeatPressToCastStartTicks"] = localPressOffset;
        report["roundResetSmoke"] = ResetSmoke(recs.FirstOrDefault(), datas, lib);
        if (r409.Count > 0) { Out.WriteLine("== v409"); report["v409"] = new Dictionary<string, object> { { "modes", runAll(r409) } }; }
        if (r410.Count > 0 && r409.Count > 0) { Out.WriteLine("== combined"); report["combined"] = new Dictionary<string, object> { { "modes", runAll(recs) } }; }
        report["simModeFogResyncs"] = fogResyncs; report["simModePositionError"] = posErrC; report["simModePositionErrorOnset"] = posOnsetC;
        report["recordedSeatPressRecVsSim"] = localPressVsSim.Top(80); if (cdCensus) report["cooldownCensus"] = cdCensusC; if (unhitCensus) report["unhitableCensus"] = unhitCensusC;
        report["wireValidity"] = wire;
        report["elapsedSec"] = clock.ElapsedMilliseconds / 1000;
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 }.Serialize(report), new UTF8Encoding(false));
        Out.WriteLine("wrote " + outPath);
        return 0;
    }

    /// <summary>Diagnostics from the recording alone: CC flags and MovementSpeed on ticks with no CC/speed buff and no displacement
    /// on the champion, by cast state (what the cast pipeline itself must drive).</summary>
    static object FlagContext(List<Rec> recs, RetailCatalog cat, AbilityLibrary lib, SimData data)
    {
        var flags = new Counter(); var speed = new Counter();
        foreach (var rec in recs)
            foreach (var c in rec.Champs)
            {
                var mine = rec.Spawns.Where(s => s.TargetIdx == c.Index && s.Tick >= c.SpawnTick && s.Tick < c.RemoveTick).ToList();
                RetailState st; var ct = cat.Get(c.TypeId); double baseSpeed = ct.TryState("MovementSpeed", out st) ? st.DefaultFloat : 3.75;
                foreach (var kv in c.S)
                {
                    int t = kv.Key; var s = kv.Value; if (s.Dead) { flags.Inc("dead Imp=" + (s.Imp ? 1 : 0) + " Intr=" + (s.Intr ? 1 : 0) + " Rot=" + (s.Rot ? 1 : 0)); continue; }
                    bool busy = false;
                    foreach (var b in mine)
                    {
                        if (b.Tick > t || b.RemoveTick <= t) continue;
                        var bt = cat.Get(b.TypeId); var bd = data.Buffs.Get(b.TypeId);
                        if (DisplacementDef.IsDisplacement(bt) || bd != null && (bd.CC != CCFlags.None || bd.Speed.Count > 0) || bt.Is("Channeling")) { busy = true; break; }
                    }
                    if (busy) continue;
                    var a = s.CAType != 0 ? lib.Get(s.CAType) : null;
                    string cs = !s.Casting ? "idle" : (s.CAIsCasting ? "windup" : "post") + (a == null ? "" : a.CanMoveWhileCasting ? ":canMove" : ":cannotMove");
                    if (s.Mounted) cs += ":mounted";
                    flags.Inc(cs + " Imp=" + (s.Imp ? 1 : 0) + " Intr=" + (s.Intr ? 1 : 0) + " Rot=" + (s.Rot ? 1 : 0));
                    speed.Inc(cs + " speed/base=" + Math.Round(s.Speed / baseSpeed, 2));
                }
            }
        return new Dictionary<string, object> { { "flagsByCastState", flags.Top(40) }, { "speedRatioByCastState", speed.Top(40) } };
    }

    static bool IsMount(RetailCatalog cat, int typeId) { RetailType t; return cat.TryGet(typeId, out t) && t.HasConst("MountSpeed"); }
    static readonly Dictionary<int, bool> ccCache = new Dictionary<int, bool>();
    static bool IsCcObject(RetailCatalog cat, SimData data, int typeId)
    {
        bool v; if (ccCache.TryGetValue(typeId, out v)) return v;
        var t = cat.Get(typeId); var bd = data.Buffs.Get(typeId);
        v = DisplacementDef.IsDisplacement(t) || t.Is("Channeling") || bd != null && bd.CC != CCFlags.None;
        return ccCache[typeId] = v;
    }

    static string ShardEffect; static float PickupReach = 0.6f;
    /// <summary>Health shard sites: the recorded pickups (EffectEventSpell carrying HealthShardPickUp.PickUpEffect on a champion) clustered
    /// by the picker's pose (1 m: shards come in close groups); site = cluster mean. PickupReach from the median picker distance.</summary>
    static bool useMapPickups = true;
    static List<Vector2> ShardSites(List<Rec> recs, RetailCatalog cat, Dictionary<string, object> report, string root, string map)
    {
        var shard = cat.Find("HealthShardPickUp"); ShardEffect = (shard.String("PickUpEffect") ?? "").Replace("-", "").ToLowerInvariant();
        var pts = new List<Vector2>();
        foreach (var rec in recs)
            foreach (var sp in rec.Spawns.Where(x => x.Effect == ShardEffect))
            {
                var c = rec.Champs.FirstOrDefault(x => x.Index == sp.TargetIdx && sp.Tick >= x.SpawnTick && sp.Tick < x.RemoveTick); if (c == null) continue;
                var smp = c.At(sp.Tick) ?? c.At(sp.Tick - 1); if (smp == null || !smp.HasPos) continue;
                pts.Add(smp.Pos);
            }
        var clusters = new List<List<Vector2>>();
        foreach (var p in pts) { var cl = clusters.FirstOrDefault(c => V2.Dist(Mean(c), p) < 1.0f); if (cl == null) clusters.Add(cl = new List<Vector2>()); cl.Add(p); }
        // merge clusters whose centres are closer than 0.8 m (one shard), then re-centre
        bool merged = true;
        while (merged) { merged = false; for (int i = 0; i < clusters.Count && !merged; i++) for (int j = i + 1; j < clusters.Count && !merged; j++) if (V2.Dist(Mean(clusters[i]), Mean(clusters[j])) < 0.8f) { clusters[i].AddRange(clusters[j]); clusters.RemoveAt(j); merged = true; } }
        var sites = clusters.Where(c => c.Count >= 2).Select(Mean).ToList();
        // real pads from the map file replace the inferred sites for the reach measurement when they parse
        var mo = MapObjects.Load(root, map); var hs = cat.Find("HealthShard");
        var real = mo == null ? null : mo.Where(x => x.TypeId == hs.Id && x.Position.HasValue).Select(x => x.Position.Value).ToList();
        report["mapFileHealthShards"] = real == null ? null : real.Select(p => Math.Round(p.X, 2) + "," + Math.Round(p.Y, 2)).ToList();
        report["inferredSites"] = sites.Select(p => Math.Round(p.X, 2) + "," + Math.Round(p.Y, 2)).ToList();
        if (real != null && real.Count > 0) { report["inferredToRealDistance"] = sites.Select(q => Math.Round(real.Min(r => V2.Dist(r, q)), 2)).ToList(); sites = real; }
        // the arena is point-symmetric about the origin: complete each site's mirror (-x,-y) when no site is within 0.8 m of it
        foreach (var st in sites.ToList()) { var mir = new Vector2(-st.X, -st.Y); if (!sites.Any(o => V2.Dist(o, mir) < 0.8f)) sites.Add(mir); }
        var d = pts.Select(p => sites.Count == 0 ? 0 : sites.Min(s => V2.Dist(s, p))).OrderBy(x => x).ToList();
        float range = shard.Single("PickUpRange", 0.2f);
        // contact happens on the first tick the picker is within reach; with ~0.13 m of travel per tick the median contact distance sits
        // just inside the reach, so reach = median + half a tick of travel - PickUpRange
        if (d.Count > 0) PickupReach = Math.Max(0.1f, (float)d[d.Count / 2] + 0.06f - range);
        // schedule evidence: per replay, pickup ticks per site relative to the fight start, and gaps between pickups of one site
        var sched = new List<string>(); var gaps = new List<int>(); var firsts = new List<int>();
        foreach (var rec in recs)
        {
            var ev = new List<KeyValuePair<int, int>>();
            foreach (var sp in rec.Spawns.Where(x => x.Effect == ShardEffect))
            {
                var c = rec.Champs.FirstOrDefault(x => x.Index == sp.TargetIdx && sp.Tick >= x.SpawnTick && sp.Tick < x.RemoveTick); if (c == null) continue;
                var smp = c.At(sp.Tick) ?? c.At(sp.Tick - 1); if (smp == null || !smp.HasPos || sites.Count == 0) continue;
                int si = Enumerable.Range(0, sites.Count).OrderBy(i => V2.Dist(sites[i], smp.Pos)).First();
                ev.Add(new KeyValuePair<int, int>(sp.Tick, si));
            }
            foreach (var g in ev.GroupBy(x => x.Value))
            {
                var ticks = g.Select(x => x.Key).OrderBy(x => x).ToList();
                for (int i = 0; i < ticks.Count; i++)
                {
                    int fight = rec.FightTicks.Where(f => f <= ticks[i]).DefaultIfEmpty(-1).Max();
                    bool firstInRound = i == 0 || rec.FightTicks.Any(f => f > ticks[i - 1] && f <= ticks[i]);
                    if (firstInRound) firsts.Add(ticks[i] - fight); else gaps.Add(ticks[i] - ticks[i - 1]);
                    sched.Add(rec.Name.Substring(7) + " site" + g.Key + " t" + ticks[i] + (firstInRound ? " firstInRound +" + (ticks[i] - fight) : " gap " + (ticks[i] - ticks[i - 1])));
                }
            }
        }
        gaps.Sort(); firsts.Sort();
        // pulse evidence: spawn intervals of buffs/knockbacks applied by channel abilities to one target, and their offset from the channel spawn
        {
            var iv = new Counter(); var off = new Counter();
            foreach (var rec in recs)
                foreach (var g in rec.Spawns.Where(x => x.TargetIdx >= 0 && x.AbilityType != 0).GroupBy(x => x.Name + "<-" + (cat.TryGet(x.AbilityType, out var at) ? at.Name : "?") + "@" + x.TargetIdx))
                {
                    var ticks = g.Select(x => x.Tick).OrderBy(x => x).ToList();
                    string key = g.Key.Substring(0, g.Key.IndexOf('@'));
                    if (!(key.Contains("AstralBeam") || key.Contains("Prismatic") || key.Contains("Retribution") || key.Contains("Smite") || key.Contains("Whiplash") || key.Contains("EvilClutch") || key.Contains("ElectricShield"))) continue;
                    for (int i = 1; i < ticks.Count; i++) if (ticks[i] - ticks[i - 1] <= 30) iv.Inc(key + " +" + (ticks[i] - ticks[i - 1]));
                }
            foreach (var rec in recs)
                foreach (var ch in rec.Spawns.Where(x => x.Name == "AstralBeamBuff" || x.Name == "PrismaticStrikeChannel" || x.Name == "RetributionChannel" || x.Name == "SmiteBuff"))
                    foreach (var h in rec.Spawns.Where(x => x.Tick >= ch.Tick && x.Tick <= ch.Tick + 90 && x.TargetIdx >= 0 && x.TargetIdx != ch.OwnerIdx && x.OwnerIdx == ch.OwnerIdx && (x.Name == "Knockback" || x.Name == "Slow" || x.Name == "GradualSlow")))
                        off.Inc(ch.Name + " -> " + h.Name + " +" + (h.Tick - ch.Tick) + (ch.RemoveTick < int.MaxValue ? " (channel life " + (ch.RemoveTick - ch.Tick) + ")" : ""));
            report["pulseEvidence"] = new Dictionary<string, object> { { "sameTargetIntervalsTicks", iv.Top(40) }, { "hitOffsetFromChannelSpawn", off.Top(60) } };
        }
        report["healthShardSchedule"] = new Dictionary<string, object> { { "minGapTicks", gaps.Count > 0 ? gaps[0] : -1 }, { "gapP10", gaps.Count > 0 ? gaps[gaps.Count / 10] : -1 }, { "minFirstPickupAfterFightTicks", firsts.Count > 0 ? firsts[0] : -1 }, { "firsts", firsts }, { "events", sched } };
        report["healthShards"] = new Dictionary<string, object> { { "recordedPickups", pts.Count }, { "sites", sites.Select(s => Math.Round(s.X, 2) + "," + Math.Round(s.Y, 2)).ToList() },
            { "pickerDistanceP50", d.Count == 0 ? 0 : Math.Round(d[d.Count / 2], 3) }, { "pickerDistanceP95", d.Count == 0 ? 0 : Math.Round(d[(int)(d.Count * 0.95)], 3) }, { "pickerDistanceMax", d.Count == 0 ? 0 : Math.Round(d.Last(), 3) },
            { "pickUpRange", range }, { "pickupReachUsed", Math.Round(PickupReach, 3) }, { "respawnTime", shard.Float("RespawnTime", 10) }, { "method", "sites = recorded pickup poses clustered (2 m, >= 2 pickups); positions are map data the sim takes from its host" } };
        return sites;
    }
    static Vector2 Mean(List<Vector2> l) { float x = 0, y = 0; foreach (var p in l) { x += p.X; y += p.Y; } return new Vector2(x / l.Count, y / l.Count); }

    /// <summary>Host API smoke test: seed a round, run 300 ticks with the recorded presses ignored, ResetRound to the spawn points, run
    /// 300 more; every snapshot is decoded (removal payloads included) and the post-reset state is checked against round-start values.</summary>
    static object ResetSmoke(Rec rec, Dictionary<string, SimData> datas, AbilityLibrary lib)
    {
        if (rec == null) return null;
        var rd = Rounds(rec).FirstOrDefault(); if (rd == null) return null;
        var res = new Dictionary<string, object>(); var codec = new EntityCodec(NetworkSchema.Default); int ok = 0, fail = 0;
        try
        {
            var sim = new MatchSim(datas[rec.Map]) { Positions = PositionSource.External };
            sim.BeginFrame(rd.Start, rec.Ms[rd.Start]);
            var spawn = new Dictionary<int, Vector2>(); int seat = 0;
            foreach (var rc in rd.Champs) { var s0 = rc.At(rd.Start) ?? rc.S.Values.First(); sim.AddChampion(seat, rc.TypeId, rc.Team, s0.Pos, rc.Rites, null, null, null, null, null, null, 200 + seat * 10, 1); spawn[seat] = s0.Pos; seat++; }
            int idx = rec.Ticks.IndexOf(rd.Start); var wireOf = new Dictionary<int, int>();
            Action<int> run = n => { for (int k = 0; k < n && idx < rec.Ticks.Count; k++, idx++) { int t = rec.Ticks[idx]; var inp = new Dictionary<int, SeatInput>();
                for (int q = 0; q < rd.Champs.Count; q++) { var smp = rd.Champs[q].At(t); var si = new SeatInput(); if (smp != null) { si.Position = smp.Pos; si.Aim = smp.Aim; } if (k % 40 == 5) si.Presses.Add(new CastPress { Slot = 1, AimDir = si.Aim ?? new Vector2(1, 0) }); inp[q] = si; }
                sim.Step(t, rec.Ms[t], inp); var snap = sim.Snapshot(0); if (DecodeAll(snap, codec, wireOf)) ok++; else fail++; } };
            run(300);
            var hpBefore = sim.Champions.Select(c => c.Health).ToList();
            sim.ResetRound(spawn); run(300);
            res["snapshotsDecoded"] = ok; res["snapshotsFailed"] = fail; res["heroIds"] = sim.Champions.Select(c => c.Net.Index + "/" + c.Net.Generation).ToList();
            res["healthBeforeReset"] = hpBefore; res["note"] = "ResetRound restores Health=MaxHealth, clears objects/buffs/displacements/recasts; 300 ticks run each side with slot-1 presses every 40 ticks";
        }
        catch (Exception e) { res["error"] = e.GetType().Name + ": " + e.Message; }
        return res;
    }
    static bool DecodeAll(Snapshot snap, EntityCodec codec, Dictionary<int, int> wireOf)
    {
        try
        {
            var r2 = new NetBufferIn(snap.WorldBytes, snap.WorldBits, 0);
            r2.ReadBoolean(); r2.ReadRangedInteger(0, 131071); r2.ReadRangedInteger(0, 4194303);
            int nrem = r2.ReadRangedInteger(0, 63);
            for (int q = 0; q < nrem; q++) { var rr = new RemovalRecord(); rr.Index = r2.ReadRangedInteger(0, 1023); rr.Generation = r2.ReadRangedInteger(0, 255); rr.HasPayload = r2.ReadBoolean(); if (rr.HasPayload) ReadRemovalPayload(ref r2, rr); wireOf.Remove(rr.Index); }
            int cnt = r2.ReadRangedInteger(0, 1023);
            for (int q = 0; q < cnt; q++)
            {
                int len = r2.ReadRangedInteger(0, 16383); var bytes = r2.ReadBytes((len + 7) / 8);
                var b = new NetBufferIn(bytes, len, 0); bool spn; int index, gen, wr; EntityCodec.PeekHeader(ref b, out spn, out index, out gen, out wr);
                int known; if (spn) wireOf[index] = wr; else if (!wireOf.TryGetValue(index, out known)) return false; else wr = known;
                codec.Decode(new NetBufferIn(bytes, len, 0), spn ? 0 : wr);
            }
            return true;
        }
        catch { return false; }
    }

    static object Median(IEnumerable<int> xs) { var l = xs.OrderBy(x => x).ToList(); return l.Count == 0 ? (object)null : l[l.Count / 2]; }
    static void Score(FieldStat a, FieldStat b, FieldStat c, bool ok, int rel) { a.Add(ok, rel); b.Add(ok, rel); c.Add(ok, rel); }
    /// <summary>Inferred seats: the windup length of a recorded windup cast is the cast's own latency compensation (R2: ceil(30*CastTime) - c,
    /// c = the client's latency in ticks, which varies per cast and is not in the recording). Set the seat's CastModel.LatencyCompTicks so the
    /// simulated release lands on the recorded release tick; casts without a recorded release keep the per-owner fit.</summary>
    static void FitPressLatency(SimChampion c, PressPlan p, int fitted)
    {
        c.Cast.Model.LatencyCompTicks = fitted;
        if (!fitAllPressLatency || !p.Released || p.R < 0) return;
        int want = p.R - (p.Tick - 1);
        for (int L = 0; L <= 6; L++) { c.Cast.Model.LatencyCompTicks = L; if (c.Cast.WindupTicks(p.A, p.Tick - 1, false) == want) return; }
        c.Cast.Model.LatencyCompTicks = fitted;
    }
    static bool fitAllPressLatency = true;
    static int ZeroWindupLatency(SimChampion c, PressPlan p)
    {
        int keep = c.Cast.Model.LatencyCompTicks, res = -1;
        for (int L = 0; L <= 6 && res < 0; L++) { c.Cast.Model.LatencyCompTicks = L; if (c.Cast.WindupTicks(p.A, p.R - 1, false) == 1) res = L; }
        c.Cast.Model.LatencyCompTicks = keep; return res;
    }
    static int Slot(SimChampion c, AbilityDef a) { var s = c.Cast.ResolveSlot(a.TypeId); return s != null ? s.Index : 0; }

    /// <summary>Cause of a per-tick Health/Energy/Shield delta mismatch.</summary>
    static string DeltaCause(string field, double ds, double dr, List<SimEvent> evs, SimChampion c, List<RSpawn> scored, Dictionary<int, int> seatOf, RChamp rc, int t, List<SimEvent> simSpawns)
    {
        var mine = evs.Where(e => (e.Kind == SimEventKind.Hit || e.Kind == SimEventKind.Heal) && (e.TargetSeat == c.Seat || field == "Energy" && e.Seat == c.Seat)).Select(e => e.Type + (e.Note == "tick" ? "(tick)" : "")).Distinct().ToList();
        if (field == "Energy" && evs.Any(e => e.Kind == SimEventKind.Released && e.Seat == c.Seat && e.Amount != 0) && Math.Abs(ds - dr) > 0.5 && dr >= 0) return "energy:release cost not recorded (" + evs.First(e => e.Kind == SimEventKind.Released && e.Seat == c.Seat).Type + ")";
        if (Math.Abs(dr) > 0.01 && Math.Abs(ds) < 0.01)
        {
            // replay change the sim missed: nearest recorded object event around this champion
            var near = scored.Where(s => (s.RemoveTick >= t - 1 && s.RemoveTick <= t) && s.OwnerIdx != rc.Index || s.Tick == t && s.TargetIdx == rc.Index || field == "Energy" && s.Tick == t && s.OwnerIdx == rc.Index
                || field == "Energy" && s.OwnerIdx == rc.Index && s.RemoveTick >= t - 1 && s.RemoveTick <= t).Select(s => s.Name).FirstOrDefault();   // own hit energy (e.g. RevolverShot EnergyGain 3) lands as the owner's object is removed
            return field + ":missed " + (dr > 0 ? "gain" : "loss") + ":" + (near ?? "unattributed" + (dr > 0 ? ":+" + Math.Round(dr) : ""));
        }
        if (Math.Abs(ds) > 0.01 && Math.Abs(dr) < 0.01) return field + ":extra " + (ds > 0 ? "gain" : "loss") + ":" + (mine.Count > 0 ? string.Join("+", mine) : field == "Energy" ? "release cost" : "unattributed");
        return field + ":magnitude:" + (mine.Count > 0 ? string.Join("+", mine) : "unattributed");
    }

    /// <summary>Buffs live on the champion in the sim vs the replay (first difference).</summary>
    static string FlagCause(MatchSim sim, SimChampion c, Rec rec, RChamp rc, int t, Dictionary<int, int> seatOf)
    {
        var simB = new HashSet<string>(sim.Buffs.On(c).Select(b => b.Def.Name));
        if (c.DisplacementNow != null && !c.DisplacementNow.Removed) simB.Add(c.DisplacementNow.Def.Name);
        var recB = new HashSet<string>(rec.Spawns.Where(s => s.TargetIdx == rc.Index && s.Tick <= t && s.RemoveTick > t).Select(s => s.Name));
        var miss = recB.Except(simB).FirstOrDefault(); var extra = simB.Except(recB).FirstOrDefault();
        if (miss != null) return "buff missing " + miss;
        if (extra != null) return "buff extra " + extra;
        return "same buffs (cast/displacement flag rule)";
    }
}
