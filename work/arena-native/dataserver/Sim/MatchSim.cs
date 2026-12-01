// MatchSim: one host-agnostic match simulation composed from the data-driven libraries.
//
//   Data (RetailCatalog)        types, constants, inheritance
//   Rites (RiteLoadout)         equipped battlerites -> EffectiveType (constants seen through the loadout), ability replacement
//   Cast (AbilitySystem)        per-champion cast pipeline: presses -> Started / Released / Interrupted, cast fields, energy cost
//   Components (Projectile)     projectile flight + contacts (contacts before the map pass), retail map sweep
//   Strikes (Melee/Throw/Area/PBAoE)  shape tests on pre-move poses, landings, pulses
//   Movement (Displacement, Locomotion)  Dash / TravelBuff / Knockback motion and phase flags; command-driven walking
//   Effects (BuffSystem, Modifications, Applications)  buffs and who/when/how long they apply, MovementSpeed fold, CC flags
//   Vitals (Vitals)             Health / recovery ceiling / Shield / Energy / Rage / death (all damage and heals go through it)
//   Movement.KnockbackRules     whether a hit knocks back, where to, for how long
//   Kits (KitRegistry)          per-object bespoke residue (Ashka) as effect records the sim applies
//   Runtime (World)             every entity's synced fields; BuildSnapshot produces client envelopes
//
// Tick order (specs: projectile.md, melee-throw-area.md, effects-and-buffs.md, movement.md, cast-pipeline.md):
//   1. BeginFrame(tick, world ms). Character views = poses of the previous tick (pre-move), flags as of the previous tick.
//   2. Buffs: expiry and Ticks events on the world clock (dt = this tick's frame time) -> periodic damage / heal.
//   3. Live objects tick against the pre-move views: projectiles (character contacts, then range end, then map), melee lifetime,
//      throw landings, area pulses, PBAoE impacts. Hits resolve immediately (damage, heal, shield, energy, buffs, knockbacks).
//   4. Movement: active displacement (newest wins) steps the champion; otherwise locomotion (Simulated) or the host pose (External).
//   5. Casts: presses queued, AbilitySystem.Step with status flags from the modification fold; Released spawns the cast object
//      with the champion's post-move pose (melee resolves its hit list on spawn against the pre-move views).
//   6. Deaths (Health <= 0 -> IsDead, buffs cleared, cast interrupted).
//   7. Synced fields of every entity written to the Runtime World (hero NetworkMovement tail every tick).
// Ages use the world clock (ms) everywhere. No transport: the host feeds SeatInput per tick and pulls snapshots/events.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Cast;
using DataHost.Components;
using DataHost.Effects;
using DataHost.Movement;
using DataHost.Rites;
using DataHost.Kits;
using DataHost.Vitals;
using VitalsState = DataHost.Vitals.Vitals;
using DataHost.RetailServer;
using DataHost.Strikes;
using Gameplay;
using MathCore;

namespace DataHost.Sim
{
    public enum PositionSource { Simulated, External }

    /// <summary>One cast press (applied on the tick of the Step call it is submitted with).</summary>
    public struct CastPress
    {
        public int Slot; public bool Ex;
        /// <summary>Aim direction at the press (the server's aim at release; normalized by the sim).</summary>
        public Vector2 AimDir;
        /// <summary>Cursor world point (throws, AOE projectiles, travels, areas); null = owner pos + AimDir * AimLength.</summary>
        public Vector2? Cursor;
        /// <summary>Force this ability (battlerite variant, replay seed). 0 = resolve from the slot.</summary>
        public int ForceAbility;
        /// <summary>Replay mode: start even when a cast rule would reject (the rejection is still logged).</summary>
        public bool Seeded;
    }

    /// <summary>Per-seat input for one tick.</summary>
    public sealed class SeatInput
    {
        /// <summary>Normalized move direction (one locomotion command of this tick's frame time).</summary>
        public Vector2 Move;
        /// <summary>Explicit client commands (overrides Move when set).</summary>
        public List<MoveCommand> Commands;
        /// <summary>Index into Commands of the client frame that carried this tick's cast press (live host: the frame whose client cast
        /// counter moved). Retail runs each client command's cast intake before that command's movement (v409 Jamila Elusive Strike
        /// charged: the cast-start tick already decays Velocity by friction, IsMovementImpaired 1), so commands from this index on
        /// execute after the cast stage with the cast's movement rules. Null = every command before the casts (offline drills, gates).</summary>
        public int? PressCommandIndex;
        public Vector2? Aim; public float AimLength = 5;
        /// <summary>PositionSource.External: the host's pose for this champion this tick.</summary>
        public Vector2? Position;
        public readonly List<CastPress> Presses = new List<CastPress>();
        /// <summary>Cancel / interrupt input (windup or channel).</summary>
        public bool Cancel;
        /// <summary>Client cast counter (#Xd.#c, +1 per client-predicted cast) and its slot (#Xd.#a, 1-based here). Each increment over the
        /// champion's last seen counter is one press of CastSlot (specs/feel.md item 3); echoed as LastClientCastCounter.</summary>
        public int? ClientCastCounter; public int CastSlot;
        /// <summary>Round trip seen by the host (ms); written as Character.Latency (seconds). Null = keep the last value.</summary>
        public float? LatencyMs;
    }

    public enum SimEventKind { Spawn, Remove, Hit, Heal, Death, CastStarted, Released, Interrupted, Rejected, TriggerSkipped }

    public struct SimEvent
    {
        public SimEventKind Kind; public int Tick; public string Type; public int TypeId; public int Seat, TargetSeat; public double Amount; public string Note;
        public string Category;   // CastObject, Buff, Knockback, FollowUp, Other
        public int EntityIndex, Generation;
        public override string ToString() { return Tick + " " + Kind + " " + Type + " s" + Seat + (TargetSeat >= 0 ? "->s" + TargetSeat : "") + (Amount != 0 ? " " + Amount.ToString("0.##") : "") + (Note != null ? " (" + Note + ")" : ""); }
    }

    /// <summary>One champion: retail type, loadout, cast pipeline, effect stats, motion.</summary>
    public sealed class SimChampion : IEffectTarget
    {
        public int Seat, Team; public RetailType Type; public RiteLoadout Loadout; public AbilitySystem Cast; public AbilityLibrary Lib;
        public Entity Net;
        public readonly StatBlock StatsBlock = new StatBlock();
        public StatBlock Stats { get { return StatsBlock; } }
        public Vector2 Position, PrevPosition, Aim = new Vector2(1, 0); public float AimLength = 5;
        public float SpellRadius = 0.6f, MapRadius = 0.6f, PhysicsRadius = 0.6f, Mass = 1f, BaseSpeed = 3.75f;
        public readonly Locomotion Walk = new Locomotion();
        public readonly CharacterDisplacements Motion = new CharacterDisplacements();
        public Displacement DisplacementNow; public Entity DisplacementEntity;
        public MotionFlags MotionFlags;
        public bool Dead; public CastFields Fields; public double MoveFraction = 1;
        /// <summary>Host-owned CC (round phases: pre-fight freeze, round end). Not a buff, not on any entity.</summary>
        public CCFlags ExternalCC;
        /// <summary>Cast-driven IsMovementImpaired: the current cast (windup and post) has CanMoveWhileCasting False (v410: 4,047/4,047 such ticks).</summary>
        public bool CastImpaired { get { var a = Pipe != null ? Pipe.Current : Cast == null ? null : Cast.Current; return a != null && !a.CanMoveWhileCasting; } }
        public bool WasMoving;
        /// <summary>Resources (Health, recovery ceiling, Shield, Energy, Rage, death): DataHost.Vitals.</summary>
        public VitalsState V;
        public int LastClientCastCounter = -1; public float LatencyMs = -1;
        /// <summary>Walking state per tick (MovementSpeed, impaired) for commands evaluated at their own time (MatchSim.WalkStateAtCommandTime).</summary>
        public readonly Dictionary<int, float[]> WalkHistory = new Dictionary<int, float[]>();
        /// <summary>Cast backend actually driving presses / windups / releases (RetailServer.ICastPipeline). Library: wraps Cast. Retail
        /// (DATAHOST_CAST=retail): the retail cast authority; Cast stays as the library shadow for slots, charged / recast / booster.</summary>
        public ICastPipeline Pipe;
        /// <summary>Retail walk (DATAHOST_CAST=retail, sim positions); null = the library Locomotion in Walk.</summary>
        public IWalkPipeline WalkPipe;
        public bool RetailCast { get { return Pipe != null && !(Pipe is LibraryCastPipeline); } }
        public Vector2 LastInput;
        public double DamageDone, HealingDone;
        // press bookkeeping: submitted presses consumed in order by Started events
        internal readonly List<KeyValuePair<int, CastPress>> PressLog = new List<KeyValuePair<int, CastPress>>();
        internal CastPress CurrentPress; internal int EventCursor;
        public EntityId Id { get { return new EntityId(Net.Index, Net.Generation); } }
        public double Health { get { return V.Health; } }
        public double Energy { get { return V.Energy; } }
        public double Shield { get { return V.Shield; } }
        public double MaxRecoveryHealth { get { return V.MaxRecoveryHealth; } }
        public bool Flag(string n) { return Stats.IsSet(n); }
        /// <summary>Dead champions carry IsMovementImpaired and IsInterrupted (v410: 6,399/6,399 dead ticks), not IsRotationImpaired.</summary>
        public bool IsMovementImpaired { get { return Flag(StatNames.IsMovementImpaired) || MotionFlags.IsMovementImpaired || CastImpaired || Dead || (ExternalCC & CCFlags.MovementImpaired) != 0; } }
        public bool IsInterrupted { get { return Flag(StatNames.IsInterrupted) || MotionFlags.IsInterrupted || Dead || (ExternalCC & CCFlags.Interrupted) != 0; } }
        public bool IsRotationImpaired { get { return Flag(StatNames.IsRotationImpaired) || MotionFlags.IsRotationImpaired || (ExternalCC & CCFlags.RotationImpaired) != 0; } }
        /// <summary>Displacement flag, or a live buff in BuffCatalog.UnHitableBuffs (BuffUnHitable, refreshed by MatchSim before the sweep and the snapshot).</summary>
        public bool IsUnHitable { get { return MotionFlags.IsUnHitable || BuffUnHitable; } }
        public bool BuffUnHitable;
        /// <summary>Displacement flag, a live buff in BuffCatalog.ImmaterialBuffs, or Dead (v410+v409: Dead is 339,381/339,381 IsImmaterial).
        /// Skips DynamicSpatialCollision.SolvePosition body push both as mover and as blocker.</summary>
        public bool IsImmaterial { get { return MotionFlags.IsImmaterial || BuffImmaterial || Dead; } }
        public bool BuffImmaterial, PrevImmaterial;
        /// <summary>Synced MovementSpeed: modification fold (buffs) truncated to 0.01. The cast movement fraction is NOT in the synced
        /// value (v410: speed/base = 1.00 on 20,172/20,172 buff-free casting ticks); it only scales walking.</summary>
        public double MovementSpeed
        {
            get
            {
                var s = Stats.Get(StatNames.MovementSpeed);
                double v = s == null ? BaseSpeed : s.Synced;
                return v;
            }
        }
        public override string ToString() { return "s" + Seat + " " + Type.Name; }
    }

    public enum ObjKind { Projectile, Melee, Throw, Area, PBAoE, Buff, Displacement, Generic }

    /// <summary>A live cast object / follow-up / buff entity owned by the sim.</summary>
    public sealed class SimObject
    {
        public ObjKind Kind; public RetailType Type; public EffectiveType Eff; public SimChampion Owner; public int AbilityType; public string Category;
        public Entity Net; public EntityId Id;
        public Projectile P; public Melee M; public Throw T; public AreaObject A; public PBAoE B; public BuffInstance Buff; public Displacement D;
        public int SpawnMs, RemoveAtMs = int.MaxValue, PierceSeen, RecastKey; public bool Dead, Silent;
        /// <summary>Owner-recipient applications already done by this object (once per object).</summary>
        public readonly HashSet<int> OwnerApplied = new HashSet<int>();
        /// <summary>Characters already contacted by a Dash object (dedup across moving ticks).</summary>
        public HashSet<EntityId> DashHits;
        public SimChampion Target;
        /// <summary>Non-champion object this buff is attached to (e.g. Swarm on Queen).</summary>
        public SimObject HostObject;
        /// <summary>Targets already contacted by a Dash displacement object.</summary>
        public HashSet<EntityId> DashHitSeen;
    }

    public sealed class SimConfig
    {
        public string GameRoot = @"D:\Steam\steamapps\common\Battlerite";
        public string MapGuid = "37bc7bd5353c26b4e93cb844b3c67c12";
        /// <summary>Map polygons switched off (open spawn gates during rounds).</summary>
        public List<int> DisabledGeometry = new List<int>();
        public PositionSource Positions = PositionSource.Simulated;
        /// <summary>Build the Runtime World (snapshots). Off = pure gameplay sim.</summary>
        public bool NetworkWorld = true;
        /// <summary>Also install the per-champion kit assemblies found next to DataHost.Sim.dll (DataHost.Kits.&lt;Champion&gt;.dll, static &lt;X&gt;Kit.Install).</summary>
        public bool LoadKitAssemblies = true;
    }

    /// <summary>Shared, immutable-ish data of a match (load once, reuse for many MatchSim instances).</summary>
    public sealed class SimData
    {
        public readonly RetailCatalog Catalog; public readonly NetworkSchema Schema; public readonly BuffCatalog Buffs; public readonly RiteCatalog Rites;
        public readonly MapGeometry Map; public readonly MovementMap MoveMap; public readonly StrikeMap StrikeMap; public readonly SimConfig Config;
        public SimData(SimConfig cfg, RetailCatalog cat = null, NetworkSchema schema = null)
        {
            Config = cfg;
            RetailRuntime.Install(cfg.GameRoot);
            Catalog = cat ?? RetailCatalog.Load(cfg.GameRoot);
            Schema = schema ?? NetworkSchema.Default;
            Buffs = new BuffCatalog(Catalog);
            Rites = new RiteCatalog(Catalog);
            ProjectileRules.InstallDefaults(Catalog);
            StrikeRules.InstallDefaults(Catalog);
            DataHost.Kits.Ashka.AshkaKit.Install(Catalog);
            if (cfg.LoadKitAssemblies) LoadKitAssemblies();
            Map = new MapGeometry(cfg.GameRoot, cfg.MapGuid);
            MoveMap = new MovementMap(cfg.GameRoot, cfg.MapGuid);
            StrikeMap = new StrikeMap(cfg.GameRoot, cfg.MapGuid) { SpawnBarriersUp = false };
            foreach (var g in cfg.DisabledGeometry) { Map.DisableGeometry(g); MoveMap.DisableGeometry(g); }
        }

        /// <summary>Kits installed (name -> types registered or the load error).</summary>
        public readonly SortedDictionary<string, string> Kits = new SortedDictionary<string, string>(StringComparer.Ordinal);
        static readonly List<System.Reflection.MethodInfo> kitResets = new List<System.Reflection.MethodInfo>();
        /// <summary>Host reset signal for kits (HOST-CONTRACT addition): every public static parameterless Reset() on a type of a loaded kit
        /// assembly (AlysiaKit.Reset today; Freya/Poloma/Zander/Sirius ledgers need one). Called by MatchSim on a new match and on ResetRound.</summary>
        public static void ResetKits() { foreach (var m in kitResets) { try { m.Invoke(null, null); } catch (Exception) { } } }
        static void RegisterResets(System.Reflection.Assembly asm)
        {
            const System.Reflection.BindingFlags pubStatic = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
            foreach (var t in asm.GetTypes())
            {
                foreach (var m in t.GetMethods(pubStatic))
                    if (m.Name == "Reset" && m.GetParameters().Length == 0 && !kitResets.Contains(m)) kitResets.Add(m);
                // Wire kit-exposed casting-state host hooks (JadeKit/IvaKit/DestinyKit.CastingAbility, IvaKit.CastingAbilityNow)
                // only when unset so standalone replay gates keep their own hooks.
                var fCast = t.GetField("CastingAbility", pubStatic);
                if (fCast != null && fCast.FieldType == typeof(Func<DataHost.Kits.IKitContext, EntityId, int>) && fCast.GetValue(null) == null)
                    fCast.SetValue(null, MatchSim.KitCastingAbility);
                var fCastNow = t.GetField("CastingAbilityNow", pubStatic);
                if (fCastNow != null && fCastNow.FieldType == typeof(Func<DataHost.Kits.IKitContext, EntityId, int>) && fCastNow.GetValue(null) == null)
                    fCastNow.SetValue(null, MatchSim.KitCastingAbilityNow);
            }
        }
        void LoadKitAssemblies()
        {
            RegisterResets(typeof(DataHost.Kits.Ashka.AshkaKit).Assembly);
            Kits["Ashka"] = "DataHost.Kits.dll";
            var dir = System.IO.Path.GetDirectoryName(typeof(SimData).Assembly.Location);
            // exact "DataHost.Kits.<Champion>.dll" names only: skips build leftovers (<guid>_DataHost.Kits.X.dll, *.dll.old-<stamp>)
            foreach (var f in System.IO.Directory.GetFiles(dir, "DataHost.Kits.*.dll"))
            {
                var fn = System.IO.Path.GetFileName(f);
                if (!fn.StartsWith("DataHost.Kits.", StringComparison.Ordinal) || !fn.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                string name = System.IO.Path.GetFileNameWithoutExtension(f).Substring("DataHost.Kits.".Length);
                if (name.Length == 0 || name.IndexOf('.') >= 0) continue;
                try
                {
                    var asm = System.Reflection.Assembly.Load(System.Reflection.AssemblyName.GetAssemblyName(f)); int n = 0;
                    // KitApi (KitRegistry) lives in DataHost.KitApi.dll; a kit that compiled its own copy would register in a private registry
                    if (!asm.GetReferencedAssemblies().Any(r => r.Name == "DataHost.KitApi")) { Kits[name] = "not installed: compiled its own KitApi copy, so its scripts would register in a private KitRegistry (reference bin/DataHost.KitApi.dll instead)"; continue; }
                    foreach (var t in asm.GetTypes())
                    {
                        if (!t.IsAbstract || !t.IsSealed || !t.Name.EndsWith("Kit", StringComparison.Ordinal)) continue;   // static class
                        var m = t.GetMethod("Install", new[] { typeof(RetailCatalog) }); if (m == null) continue;
                        m.Invoke(null, new object[] { Catalog }); n++;
                    }
                    Kits[name] = n > 0 ? System.IO.Path.GetFileName(f) : "no Install";
                    if (n > 0) RegisterResets(asm);
                }
                catch (Exception e) { Kits[name] = "load failed: " + (e.InnerException ?? e).Message; }
            }
        }
    }

    public sealed partial class MatchSim : IWorldQuery
    {
        public readonly SimData Data; public readonly World World; public readonly BuffSystem Buffs;
        public readonly List<SimChampion> Champions = new List<SimChampion>();
        public readonly List<SimObject> Objects = new List<SimObject>();
        /// <summary>Events of the last Step.</summary>
        public readonly List<SimEvent> Events = new List<SimEvent>();
        /// <summary>Counters of composition gaps (unrouted templates, skipped rite triggers...).</summary>
        public readonly SortedDictionary<string, int> Gaps = new SortedDictionary<string, int>(StringComparer.Ordinal);
        public int Tick { get; private set; }
        public int NowMs { get; private set; }
        int prevMs = -1; int frameMs = 34; int stepCount;
        readonly Dictionary<SimChampion, float> preMoveExternalSpeed = new Dictionary<SimChampion, float>();
        readonly List<CharacterView> views = new List<CharacterView>();
        readonly List<PhysicsBody> physicsBodies = new List<PhysicsBody>();
        readonly List<Vector2> pushedPositions = new List<Vector2>();
        /// <summary>Champion-vs-champion body push (retail DynamicSpatialCollision.SolvePosition: per walk command against previous
        /// tick's bodies + end-of-tick simultaneous pass with wall clamp).</summary>
        public static bool BodyPushEnabled = true;
        readonly Dictionary<BuffInstance, SimObject> buffObjects = new Dictionary<BuffInstance, SimObject>();
        readonly List<BuffEvent> buffEvents = new List<BuffEvent>();
        readonly Dictionary<BuffInstance, SuddenDeathTicker> suddenDeath = new Dictionary<BuffInstance, SuddenDeathTicker>();
        readonly Dictionary<string, Entity> recastEntities = new Dictionary<string, Entity>();
        readonly HashSet<BuffInstance> counterRecastOpened = new HashSet<BuffInstance>();
        readonly HashSet<Displacement> dashTouchedEnemy = new HashSet<Displacement>();
        int nextRecastSourceKey;

        public PositionSource Positions;
        public MatchSim(SimData data)
        {
            Data = data; Positions = data.Config.Positions;
            Buffs = new BuffSystem(data.Buffs) { AutoExpire = true };
            if (data.Config.NetworkWorld) World = new World(data.Schema, data.Catalog);
            SimData.ResetKits();   // kits with static per-target ledgers start clean (entity ids repeat across matches and rounds)
        }

        // ------------------------------------------------------------------ IWorldQuery
        public int NowMillis { get { return NowMs; } }
        public IReadOnlyList<CharacterView> Characters { get { return views; } }
        public bool SweepMap(Vector2 a, Vector2 b, float radius, int flags, out MapHit hit) { return Data.Map.Sweep(a, b, radius, flags, out hit); }

        void Gap(string k) { int v; Gaps.TryGetValue(k, out v); Gaps[k] = v + 1; }
        void Emit(SimEventKind k, string type, int typeId, SimChampion s, SimChampion t, double amount = 0, string note = null, string cat = null, Entity e = null)
        {
            Events.Add(new SimEvent { Kind = k, Tick = Tick, Type = type, TypeId = typeId, Seat = s == null ? -1 : s.Seat, TargetSeat = t == null ? -1 : t.Seat, Amount = amount, Note = note, Category = cat,
                EntityIndex = e == null ? -1 : e.Index, Generation = e == null ? -1 : e.Generation });
        }

        // ------------------------------------------------------------------ setup
        /// <summary>Champion from retail data with equipped battlerites. Call between BeginRound and the first Step (World frame must exist).</summary>
        public SimChampion AddChampion(int seat, int characterTypeId, int team, Vector2 position, IEnumerable<int> rites, CastModel model = null,
            double? health = null, double? energy = null, double? shield = null, double? maxRecovery = null, bool? charged = null, int entityIndex = -1, int entityGeneration = -1)
        {
            var type = Data.Catalog.Get(characterTypeId);
            var c = new SimChampion { Seat = seat, Team = team, Type = type, Position = position, PrevPosition = position };
            c.Loadout = new RiteLoadout(Data.Rites, rites ?? new int[0]);
            c.Lib = new AbilityLibrary(Data.Catalog);
            c.Cast = AbilitySystem.ForCharacter(c.Lib, characterTypeId, model);
            ApplyLoadoutToCast(c);
            CreatePipelines(c, characterTypeId, team, position, model);
            Func<string, double, double> st = (n, d) => { RetailState s; if (!type.TryState(n, out s)) return d; try { return s.DefaultFloat; } catch { return d; } };
            double maxH = st("MaxHealth", st("Health", 200)); if (maxH <= 0) maxH = st("Health", 200);
            double maxE = st("MaxEnergy", 100); if (maxE <= 0) maxE = 100;
            c.BaseSpeed = (float)st("MovementSpeed", 3.75); c.SpellRadius = (float)st("SpellCollisionRadius", 0.6); c.MapRadius = (float)st("MapCollisionRadius", 0.6);
            c.PhysicsRadius = (float)st("PhysicsCollisionRadius", c.MapRadius); c.Mass = (float)st("Mass", 1.0);
            c.V = new VitalsState(VitalsConfig.FromRetail(type));          // round-start values: Health = MRH = MaxHealth state
            if (health.HasValue) c.V.Health = health.Value;
            c.V.MaxRecoveryHealth = maxRecovery ?? Math.Max(c.V.Health, c.V.MaxRecoveryHealth);
            if (energy.HasValue) c.V.Energy = energy.Value;
            if (shield.HasValue) c.V.Shield = shield.Value;
            if (c.Cast.Charged != null) c.Cast.SetChargedReady(Tick, charged ?? true);   // Rage = 1 at the fight start
            c.Stats.Float(StatNames.MovementSpeed, c.BaseSpeed, StatNames.MovementSpeedPrecision);
            c.Stats.Flag(StatNames.IsMovementImpaired); c.Stats.Flag(StatNames.IsInterrupted); c.Stats.Flag(StatNames.IsRotationImpaired); c.Stats.Flag(StatNames.IsDead);
            c.Stats.Float(StatNames.DamageStat); c.Stats.Float(StatNames.HealingStat);
            c.Walk.Position = position; c.Walk.MovementSpeed = c.BaseSpeed; c.Walk.Radius = c.MapRadius;
            c.Walk.BodyId = seat; c.Walk.PhysicsRadius = c.PhysicsRadius; c.Walk.Mass = c.Mass;
            if (World != null)
            {
                c.Net = World.Spawn(type, new SpawnParams { Owner = seat, Index = entityIndex, Generation = entityGeneration });   // host-fixed hero ids (200, 210, ...)
                Put(c.Net, "Team", team);
                Put(c.Net, "SpawnPosition", position);
            }
            else c.Net = null;
            Champions.Add(c);
            if (World == null) fakeIds[c] = 200 + seat;
            return c;
        }
        readonly Dictionary<SimChampion, int> fakeIds = new Dictionary<SimChampion, int>();

        /// <summary>Hybrid cast backend (DATAHOST_CAST=retail): the retail cast authority for champions whose abilities are in the retail tables;
        /// champions with a ChargedAbility component (Astronomer, Paladin: charged variants + Rage) stay on the library. Recast windows,
        /// CooldownBooster and rite recasts exist only in the library (the retail server components were not shipped), so a retail champion has none.</summary>
        public static bool RetailCastRequested { get { return CastBackends.RetailRequested; } }
        void CreatePipelines(SimChampion c, int characterTypeId, int team, Vector2 position, CastModel model)
        {
            c.Pipe = new LibraryCastPipeline(c.Cast); c.WalkPipe = null;
            if (!RetailCastRequested) return;
            if (c.Cast.Charged != null) { Gap("castBackend:library(charged):" + c.Type.Name); return; }
            try
            {
                if (retailBaseline == null) { CastBackends.Host(Data.Config.GameRoot); retailBaseline = CastBackends.Host(Data.Config.GameRoot).Snapshot(); }
                IWalkPipeline walk;
                c.Pipe = CastBackends.CreateCast(c.Lib, characterTypeId, model, out walk, true, Data.Config.GameRoot, team, position.X, position.Y);
                c.WalkPipe = walk; walk.Position = position;
                Gap("castBackend:retail:" + c.Type.Name);
            }
            catch (Exception e) { c.Pipe = new LibraryCastPipeline(c.Cast); c.WalkPipe = null; Gap("castBackend:retailFailed:" + c.Type.Name + ":" + (e.InnerException ?? e).GetType().Name); }
        }
        static HashSet<string> retailBaseline;
        /// <summary>Free the retail champions/objects of this match in the process-wide retail core (call when a match or replay round ends).</summary>
        public static void ReleaseRetail(string gameRoot) { if (retailBaseline != null) CastBackends.Host(gameRoot).FreeAllExcept(retailBaseline); }

        /// <summary>Feed the loadout into the cast pipeline: replacement variants become the slot ability, ability constants
        /// (Cooldown, CastTime, EnergyCost, MaxCharges) come from EffectiveType.</summary>
        void ApplyLoadoutToCast(SimChampion c)
        {
            foreach (var s in c.Cast.Slots)
            {
                int rep = c.Loadout.ResolveAbility(s.Base.TypeId);
                if (rep != s.Base.TypeId && c.Lib.Get(rep) != null) { s.Replacement = c.Lib.Get(rep); s.Family.Add(rep); s.CooldownGroup.Add(rep); }
                foreach (int id in s.Family.ToList())
                {
                    var d = c.Lib.Get(id); if (d == null) continue;
                    var eff = c.Loadout.Effective(id);
                    if (eff.Modifiers.Count == 0) continue;
                    d.Cooldown = SafeF(eff, "Cooldown", d.Cooldown); d.CastTime = SafeF(eff, "CastTime", d.CastTime);
                    d.EnergyCost = SafeF(eff, "EnergyCost", d.EnergyCost);
                    if (d.MaxCharges > 0) { d.MaxCharges = eff.Int("MaxCharges", d.MaxCharges); if (s.Base == d) s.MaxCharges = s.Charges = d.MaxCharges; }
                    Gap("riteModifiedAbility:" + d.Name);
                }
            }
            // battlerite recasts (Lunatic, Whiplash, Riposte...): the cast pipeline owns the RecastBuff window
            foreach (var ri in c.Loadout.Rites) { var rs = RecastSpec.FromRite(ri.Type, c.Lib); if (rs != null) { c.Cast.GrantRecast(rs); Gap("riteRecastGranted:" + ri.Type.Name); } }
            foreach (var v in c.Loadout.Variants) if (v.Target != null && c.Cast.ResolveSlot(v.Target.Id) == null && c.Lib.Get(v.Target.Id) != null) Gap("riteVariantWithoutSlot:" + v.Target.Name);
        }

        public SimChampion Champion(int seat) { return Champions.FirstOrDefault(c => c.Seat == seat); }

        EntityId IdOf(SimChampion c) { return c.Net != null ? c.Id : new EntityId(fakeIds[c], 1); }
        SimChampion ChampionOf(EntityId id) { foreach (var c in Champions) if (IdOf(c) == id) return c; return null; }

        /// <summary>Start the world frame of a tick (call once per tick before AddChampion/Step on the first tick; Step calls it otherwise).</summary>
        public void BeginFrame(int tick, int ms)
        {
            if (prevMs >= 0) frameMs = Math.Max(1, ms - prevMs);
            Tick = tick; NowMs = ms; prevMs = ms;
            if (World != null) World.BeginFrame(tick, ms);
            Events.Clear();
        }

        // ------------------------------------------------------------------ external effects (environment: orbs, mount, round CC)
        /// <summary>Apply a buff the sim does not produce itself (game mode, replay mirror). Returns the instance (remove with RemoveBuff).</summary>
        public BuffInstance ApplyExternalBuff(SimChampion target, int buffTypeId, double duration, SimChampion owner = null, int abilityType = 0, double? slowFactor = null)
        {
            var def = Data.Buffs.Get(buffTypeId); if (def == null) return null;
            // General-kit cast buffs (Galopp from GaloppAbility, mid-round MountBuff from MountAbility) release in Step 5
            // after Step 4 movement in retail: hold the pre-buff MovementSpeed for Step 4 Move() and WalkHistory[Tick],
            // while Stats/WriteNetwork already carry the new speed at end of tick (v410 10/10 Galopp spawns move at
            // 5.20 m/s on dt=0 — e.g. 0.303 m vs 0.375 m on 261124-053721 r1 +14 — and local seats with lagTicks=2
            // accelerate at dt+3 instead of dt+2 on 261124-055058 r4 +33 and 261124-060238 r3 +11).
            if (stepCount > 0 && abilityType != 0 && def.Type.Path != null && def.Type.Path.StartsWith("Characters\\General", StringComparison.Ordinal)
                && def.Speed.Count > 0 && !preMoveExternalSpeed.ContainsKey(target))
            {
                var ms = target.Stats.Get(StatNames.MovementSpeed);
                preMoveExternalSpeed[target] = (float)(ms == null ? target.BaseSpeed : ms.Value.F);
            }
            buffEvents.Clear();
            var b = Buffs.Apply(new ApplyRequest { Def = def, Target = target, Owner = owner ?? (object)"external", AbilityType = abilityType, Duration = duration, SlowFactor = slowFactor, Mode = ReapplyMode.Coexist }, buffEvents);
            HandleBuffEvents(owner, "External");
            return b;
        }
        public void RemoveBuff(BuffInstance b) { RemoveBuff(b, null); }
        /// <summary>Early removal with the KitRemoveReason the buff's script should see (Triggered, Interrupted, Consumed, a RemoveSelf note...).</summary>
        public void RemoveBuff(BuffInstance b, string kitReason)
        {
            if (b == null || !b.Alive) return;
            if (kitReason != null) removalReasons[b] = kitReason;
            buffEvents.Clear(); Buffs.Remove(b, RemoveReason.External, buffEvents); HandleBuffEvents(null, null);
            removalReasons.Remove(b);
        }
        readonly Dictionary<BuffInstance, string> removalReasons = new Dictionary<BuffInstance, string>();

        // ------------------------------------------------------------------ tick
        /// <summary>Advance one tick. inputs[seat] may be null. Call BeginFrame(tick, ms) first on the very first tick only if
        /// champions were added in it; otherwise Step does it.</summary>
        public void Step(int tick, int ms, IDictionary<int, SeatInput> inputs)
        {
            if (tick != Tick || ms != NowMs || World != null && World.Tick != tick) BeginFrame(tick, ms);
            stepCount++;
            double now = ms / 1000.0;
            // 1. pre-move views
            // Refresh MotionFlags for already-active displacements before live objects sweep (Step 3), keeping Position at
            // PrevPosition (pre-move). Retail clears IsUnHitable when a TravelBuff/Dash finishes Moving (enters PostWait or
            // expires) before projectiles sweep on that tick, while newly cast displacements only spawn in Step 5 after objects
            // sweep (10-replay corpus: 27/27 displacement IsUnHitable 1->0 retail hits — 13 expired + 14 entering PostWait —
            // with 0/28 target movement on that tick and 0/93 0->1 hits from PreWait->Moving; fixes 28 1-tick-late hits vs 1).
            views.Clear();
            foreach (var c in Champions)
            {
                if (c.Motion.Active != null && !c.Motion.Active.Removed)
                    c.MotionFlags = c.Motion.Active.PeekFlags(NowMs);
                c.BuffUnHitable = Buffs.On(c).Any(b => b.Def.UnHitable);
                c.BuffImmaterial = Buffs.On(c).Any(b => b.Def.Immaterial);
                views.Add(new CharacterView { Id = IdOf(c), TypeId = c.Type.Id, Team = c.Team, Position = c.PrevPosition, SpellCollisionRadius = c.SpellRadius,
                    IsDead = c.Dead, IsUnHitable = c.IsUnHitable, IsImmaterial = c.IsImmaterial });
            }
            // 2. buffs: run kit-scripted buff ticks before Buffs.Step so DestroyAfterTicks channels (DireThornsChannel,
            // FireStorm*Channel) fire their final tick before Buffs.Step removes them as TicksDone.
            KitTickBuffs();
            buffEvents.Clear();
            Buffs.Step(now, frameMs / 1000.0, buffEvents);
            HandleBuffEvents(null, null);
            StepEnvironment();
            StepChannelPulses();
            // 3. objects
            foreach (var o in Objects.ToList()) if (!o.Dead) TickObject(o);
            Objects.RemoveAll(o => o.Dead);
            // 4. movement: snapshot solid champion bodies before anyone moves (retail #vNb.#E7b::#j3b queries the spatial grid
            // built at the end of the previous tick, using the previous tick's IsImmaterial membership).
            foreach (var c in Champions) c.BuffImmaterial = Buffs.On(c).Any(b => b.Def.Immaterial);
            if (BodyPushEnabled && Positions != PositionSource.External) BuildPhysicsBodies(usePrevImmaterial: true);
            else physicsBodies.Clear();
            foreach (var c in Champions) Move(c, inputs != null && inputs.ContainsKey(c.Seat) ? inputs[c.Seat] : null);
            // Sweep active Dash contacts in a separate pass after all champions have moved so seat order never mixes pre/post poses.
            foreach (var c in Champions)
            {
                var d = c.DisplacementNow;
                if (d != null && d.Def.Kind == DisplacementKind.Dash && d.Phase == MotionPhase.Moving && !d.ForcedStop && !d.Removed)
                    CheckDashContacts(c, d, c.PrevPosition, c.Position);
            }
            preMoveExternalSpeed.Clear();
            StepPickups();
            // 5. casts
            foreach (var c in Champions) StepCast(c, inputs != null && inputs.ContainsKey(c.Seat) ? inputs[c.Seat] : null);
            foreach (var c in Champions) WalkAfterCast(c, inputs != null && inputs.ContainsKey(c.Seat) ? inputs[c.Seat] : null);
            // A displacement installed after the movement stage (own travel/dash released by the cast stage) holds its character states
            // on its spawn tick: retail sets them as the buff spawns before the end-of-frame Collision pass (#vNb.#b::#h3b/#j3b).
            foreach (var c in Champions)
            {
                var d = c.Motion.Active;
                if (d == null || d.Removed || d == c.DisplacementNow) continue;
                c.MotionFlags = d.FlagsFor(d.Def.PreWaitTime > 0 ? MotionPhase.PreWait : MotionPhase.Moving);
            }
            if (BodyPushEnabled && Positions != PositionSource.External) ResolveBodyPush();
            KitMoved();   // after motion AND casts: objects spawned this tick get OnMoved on their spawn tick (as the kit replay gates call it)
            // Also refresh flags for any displacement installed by KitMoved() (e.g. kit knockbacks on moved objects).
            foreach (var c in Champions)
            {
                var d = c.Motion.Active;
                if (d == null || d.Removed || d == c.DisplacementNow) continue;
                c.MotionFlags = d.FlagsFor(d.Def.PreWaitTime > 0 ? MotionPhase.PreWait : MotionPhase.Moving);
            }
            // 6. deaths
            foreach (var c in Champions)
                if (!c.Dead && (c.V.IsDead || c.V.Health <= 0))
                {
                    if (!c.V.IsDead) c.V.Die(now);
                    c.Dead = true; c.Stats.Flag(StatNames.IsDead).Base = ModValue.Bool(true);
                    c.Pipe.Interrupt(tick, "dead");
                    DrainCastEvents(c);
                    buffEvents.Clear(); Buffs.RemoveAllOn(c, RemoveReason.TargetDied, buffEvents); HandleBuffEvents(null, null);
                    Emit(SimEventKind.Death, c.Type.Name, c.Type.Id, c, null);
                    DropSoulOrb(c);
                }
            foreach (var c in Champions) if (c.Cast.Charged == null) c.V.Tick(frameMs / 1000.0);   // RageTicker (Cast owns ChargedAbility rage)
            // 7. network fields
            if (World != null) WriteNetwork();
            foreach (var c in Champions) { c.PrevPosition = c.Position; c.PrevImmaterial = c.IsImmaterial; }
        }

        // ------------------------------------------------------------------ movement
        void Move(SimChampion c, SeatInput inp)
        {
            if (inp != null && inp.Aim.HasValue && V2.Len(inp.Aim.Value) > 1e-4f) { c.Aim = V2.Norm(inp.Aim.Value); c.AimLength = inp.AimLength; }
            if (inp != null) c.LastInput = inp.Move;
            var before = c.Position;
            c.DisplacementNow = c.Motion.Active;
            var step = c.Motion.Step(NowMs, c.Position, Data.MoveMap);
            bool displaced = c.DisplacementNow != null;
            c.MotionFlags = displaced ? step.Flags : default(MotionFlags);
            if (displaced && c.DisplacementNow.Def.Kind == DisplacementKind.Dash && c.DisplacementNow.Def.IsPiercing)
            {
                Vector2 endPos = Positions == PositionSource.External && inp != null && inp.Position.HasValue ? inp.Position.Value : step.Position;
                TrackDashEnemyTouch(c, c.DisplacementNow, before, endPos);
            }
            if (displaced && step.Remove)
            {
                if (Positions != PositionSource.External)
                {
                    // Update the landing pose before kit OnRemoved / FollowUp run on the arrival tick
                    // (e.g. CelestialSplit / SunriseFly arrival AOE).
                    c.Position = step.Position; c.Walk.Position = c.Position; c.Walk.Velocity = new Vector2(0, 0);
                }
                var ended = c.DisplacementNow;
                var dashObj = c.DisplacementEntity != null ? Objects.FirstOrDefault(x => x.Net == c.DisplacementEntity) : Objects.FirstOrDefault(x => x.D == ended);
                int dashAbility = dashObj != null ? dashObj.AbilityType : 0;
                RemoveDisplacementEntity(c); c.MotionFlags = default(MotionFlags);
                var follow = ended.Def.Type.TypeRef("SpellType");
                var ownerC = ChampionOf(ended.Owner);
                bool touched = dashTouchedEnemy.Remove(ended);
                // Dynamic-end piercing dashes (ElusiveStrikeCharged/Extended, ElusiveStrikeWall2/Extended + QuickStrikeUpgrade):
                // open recast on actual dash end only when the dash touched an enemy and did not bounce into a wall or get interrupted.
                if (ended.Def.Kind == DisplacementKind.Dash && ownerC != null && !ownerC.Dead && dashAbility != 0 && touched
                    && ended.Removal == RemovalReason.Expired && !step.WallHit)
                {
                    var ad = ownerC.Lib.Get(dashAbility);
                    if (ad != null)
                        foreach (var spec in ownerC.Cast.RecastSpecsFor(ad).ToList())
                            if (spec.Trigger == RecastTrigger.TravelEnd && spec.DynamicEnd)
                            { ownerC.Cast.OpenRecastWindow(spec, Tick, null, 0, NowMs); DrainCastEvents(ownerC); }
                }
                // TravelBuff projectile SpellTypes (BlackArrow -> BlackArrowProjectile) spawn on the travel's spawn tick, not on end.
                if (follow != null && ownerC != null && ended.Def.Kind != DisplacementKind.Knockback
                    && !(ended.Def.Kind == DisplacementKind.Travel && ProjectileDef.IsProjectileFamily(follow)))
                    FollowUp(follow, ownerC, c);
            }
            // Friction: 30 on foot, the buff's Friction constant while it lives (MountBuff 20; movement gate 66/66)
            c.Walk.Friction = 30f;
            foreach (var b in Buffs.On(c)) if (b.Def.Type.HasConst("Friction")) { c.Walk.Friction = b.Def.Type.Single("Friction", 30); break; }
            if (Positions == PositionSource.External)
            {
                var prevPos = c.Position;
                if (inp != null && inp.Position.HasValue) c.Position = inp.Position.Value;
                c.Walk.Position = c.Position; c.Walk.Velocity = frameMs > 0 ? (c.Position - prevPos) * (1000f / frameMs) : new Vector2(0, 0);
                if (inp != null && inp.Commands != null && inp.Commands.Count > 0) { var last = inp.Commands[inp.Commands.Count - 1]; c.Walk.LastCommandTime = last.Time; c.Walk.InputDirection = last.Input; }
                else if (inp != null) c.Walk.InputDirection = inp.Move;
            }
            else if (displaced)
            {
                c.Position = step.Position; c.Walk.Position = c.Position; c.Walk.Velocity = new Vector2(0, 0);
                // Retail acknowledges the client's commands while a dash/travel/knockback moves the hero: LastCommandTime keeps advancing
                // and InputDirection carries the player's input (v409 Jamila Elusive Strike charged: LCT +0.033 per tick through the travel,
                // Velocity 0/0). A stale LCT made the client replay every command sent during the dash from the dash's end pose.
                AcknowledgeCommands(c, inp, 0);
            }
            else if (!c.Dead) WalkCommands(c, inp, 0, inp != null && inp.PressCommandIndex.HasValue ? inp.PressCommandIndex.Value : int.MaxValue);
            else AcknowledgeCommands(c, inp, 0);
            c.WasMoving = V2.Dist(before, c.Position) > 1e-3f;
        }

        /// <summary>Sweep active Dash contacts along this tick's step a->b (Movement.Displacement.FindContact semantics).
        /// ContactAllies dashes (Intervene / InterveneExtended / Crusade) favor allies within Radius without stopping,
        /// and check enemies within EnemyRadius (or Radius) shifted by ForwardRange, triggering ForcedStop if configured.
        /// Other dashes with Radius > 0 hit enemies along the swept segment and apply RemoveOnContact / ForcedStop / Hold.</summary>
        void CheckDashContacts(SimChampion mover, Displacement d, Vector2 a, Vector2 b)
        {
            if (d.Def.Radius <= 0 && d.Def.EnemyRadius <= 0) return;
            var dashObj = Objects.FirstOrDefault(x => x.D == d && !x.Dead);
            if (dashObj == null) return;
            if (dashObj.DashHitSeen == null) dashObj.DashHitSeen = new HashSet<EntityId>();
            var rule = d.Def.Rule;
            var ab = new Vector2(b.X - a.X, b.Y - a.Y); float L2 = V2.Dot(ab, ab);
            if (rule != null && rule.ContactAllies)
            {
                // Ally contacts (Radius): favor without stopping the dash (v409 240402-051833 r2 +82..+92 Intervene).
                if (d.Def.Radius > 0)
                {
                    foreach (var ch in Champions)
                    {
                        if (ch == mover || ch.Dead || ch.IsUnHitable || ch.Team != d.Team) continue;
                        var cid = IdOf(ch);
                        if (dashObj.DashHitSeen.Contains(cid)) continue;
                        float R = d.Def.Radius + ch.SpellRadius;
                        float t = L2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(new Vector2(ch.Position.X - a.X, ch.Position.Y - a.Y), ab) / L2)) : 0;
                        var q = new Vector2(a.X + ab.X * t, a.Y + ab.Y * t);
                        if (V2.Dist(q, ch.Position) <= R) { dashObj.DashHitSeen.Add(cid); Hit(dashObj, ch, q, Relation.Allies); }
                    }
                }
                // Enemy contacts (EnemyRadius at +ForwardRange): ForcedStop on Intervene / InterveneExtended, piercing on Crusade.
                float er = d.Def.EnemyRadius > 0 ? d.Def.EnemyRadius : d.Def.Radius;
                var fwd = d.Def.ForwardRange > 0 ? d.Direction * d.Def.ForwardRange : new Vector2(0, 0);
                var ea = new Vector2(a.X + fwd.X, a.Y + fwd.Y);
                SimChampion bestEnemy = null; float bestT = float.MaxValue; Vector2 bestQ = b;
                foreach (var ch in Champions)
                {
                    if (ch == mover || ch.Dead || ch.IsUnHitable || ch.Team == d.Team) continue;
                    var cid = IdOf(ch);
                    if (dashObj.DashHitSeen.Contains(cid)) continue;
                    float R = er + ch.SpellRadius;
                    float t = L2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(new Vector2(ch.Position.X - ea.X, ch.Position.Y - ea.Y), ab) / L2)) : 0;
                    var q = new Vector2(ea.X + ab.X * t, ea.Y + ab.Y * t);
                    if (V2.Dist(q, ch.Position) <= R)
                    {
                        if (rule.ForcedStopOnContact) { if (t < bestT) { bestT = t; bestEnemy = ch; bestQ = q; } }
                        else { dashObj.DashHitSeen.Add(cid); Hit(dashObj, ch, q, Relation.Enemies); }
                    }
                }
                if (bestEnemy != null)
                {
                    dashObj.DashHitSeen.Add(IdOf(bestEnemy));
                    Hit(dashObj, bestEnemy, bestQ, Relation.Enemies);
                    d.Stop(NowMs);
                }
                return;
            }
            // Non-ally dashes (MoltenFist, Rush, RookBall, NoxiousLunge, VenomWind, ShieldDash, Impale, ElusiveStrikeCharged, ...).
            bool stopsFirst = rule != null && (rule.RemoveOnContact || rule.ForcedStopOnContact || rule.HoldUntilDuration);
            var fwd2 = d.Def.ForwardRange > 0 ? d.Direction * d.Def.ForwardRange : new Vector2(0, 0);
            var sa = new Vector2(a.X + fwd2.X, a.Y + fwd2.Y);
            SimChampion first = null; float firstT = float.MaxValue; Vector2 firstQ = b;
            foreach (var ch in Champions)
            {
                if (ch == mover || ch.Dead || ch.IsUnHitable || ch.Team == d.Team) continue;
                var cid = IdOf(ch);
                if (dashObj.DashHitSeen.Contains(cid)) continue;
                float R = d.Def.Radius + ch.SpellRadius;
                float t = L2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(new Vector2(ch.Position.X - sa.X, ch.Position.Y - sa.Y), ab) / L2)) : 0;
                var q = new Vector2(sa.X + ab.X * t, sa.Y + ab.Y * t);
                if (V2.Dist(q, ch.Position) <= R)
                {
                    if (stopsFirst) { if (t < firstT) { firstT = t; first = ch; firstQ = q; } }
                    else { dashObj.DashHitSeen.Add(cid); Hit(dashObj, ch, q, Relation.Enemies); if (dashObj.Dead || d.Removed) return; }
                }
            }
            if (first != null)
            {
                dashObj.DashHitSeen.Add(IdOf(first));
                Hit(dashObj, first, firstQ, Relation.Enemies);
                if (!dashObj.Dead && !d.Removed)
                {
                    if (rule.RemoveOnContact) Kill(dashObj, "DashHit");
                    else if (rule.ForcedStopOnContact) d.Stop(NowMs);
                    else if (rule.HoldUntilDuration) d.Hold(NowMs);
                }
            }
        }

        void AcknowledgeCommands(SimChampion c, SeatInput inp, int from)
        {
            if (inp == null || inp.Commands == null || inp.Commands.Count <= from) return;
            var last = inp.Commands[inp.Commands.Count - 1];
            if (last.Time > c.Walk.LastCommandTime) c.Walk.LastCommandTime = last.Time;
            c.Walk.InputDirection = last.Input;
            if (c.WalkPipe != null && last.Time > c.WalkPipe.LastCommandTime) c.WalkPipe.LastCommandTime = last.Time;
        }

        /// <summary>Execute the client commands [from, to) (all of a tick's single fallback command when Commands is null and from == 0).</summary>
        /// <summary>[inferred] Each command walks with the hero's MovementSpeed / IsMovementImpaired STATE at the command's own time
        /// (oracle-findings §3, RetailWalkAuthority: "MovementSpeed STATE at the command frame"): the executing tick minus the player's
        /// latency. MatchGate sim mode, v410 recording seat (Latency 67 ms = 2 ticks), per-tick step error before the first divergence:
        /// cast ticks off by 0.01-0.2 m 40 -> 28, free ticks 165 -> 156. The cast move fraction is not delayed (it starts at the cast
        /// command; delaying it too made cast steps worse). Latency unknown (LatencyMs &lt;= 0) = the executing tick's state.</summary>
        public static bool WalkStateAtCommandTime = true;
        float[] WalkStateAt(SimChampion c, int tick) { float[] h; return c.WalkHistory.TryGetValue(tick, out h) ? h : null; }

        void WalkCommands(SimChampion c, SeatInput inp, int from, int to)
        {
            float preSpd;
            c.Walk.MovementSpeed = (from == 0 && preMoveExternalSpeed.TryGetValue(c, out preSpd))
                ? preSpd
                : (float)(c.Stats.Get(StatNames.MovementSpeed) == null ? c.BaseSpeed : c.Stats.Get(StatNames.MovementSpeed).Value.F);
            c.Walk.SpeedFactor = (float)c.MoveFraction;
            c.Walk.Impaired = c.IsMovementImpaired;
            c.Walk.Immaterial = c.IsImmaterial;
            var bodies = BodyPushEnabled ? physicsBodies : null;
            if (from == 0) { c.WalkHistory[Tick] = new[] { c.Walk.MovementSpeed, c.Walk.Impaired ? 1f : 0f }; c.WalkHistory.Remove(Tick - 16); }
            int lagTicks = WalkStateAtCommandTime && c.LatencyMs > 0 ? (int)Math.Round(c.LatencyMs / 33.4f) : 0;
            if (lagTicks > 0 && c.WalkPipe == null && inp != null && inp.Commands != null && inp.Commands.Count > from)
            {
                float speedNow = c.Walk.MovementSpeed; bool impNow = c.Walk.Impaired;
                int n2 = Math.Min(to, inp.Commands.Count); float lastT = inp.Commands[inp.Commands.Count - 1].Time;
                for (int k = from; k < n2; k++)
                {
                    var cm = inp.Commands[k]; int back = lagTicks + (int)Math.Floor((lastT - cm.Time) * 30f + 1e-3f);
                    var h = WalkStateAt(c, Tick - back);
                    c.Walk.MovementSpeed = h != null ? h[0] : speedNow; c.Walk.Impaired = h != null ? h[1] != 0 : impNow;
                    c.Walk.Execute(cm, Data.MoveMap, bodies);
                }
                c.Walk.MovementSpeed = speedNow; c.Walk.Impaired = impNow;
                c.Position = c.Walk.Position;
                return;
            }
            int n = inp != null && inp.Commands != null ? Math.Min(to, inp.Commands.Count) : 0;
            if (c.WalkPipe != null)
            {   // retail walk (its own map in the retail core); mirrored into Walk for the network write
                var wp = c.WalkPipe; wp.Position = c.Position; wp.MovementSpeed = c.Walk.MovementSpeed; wp.Friction = c.Walk.Friction; wp.Impaired = c.Walk.Impaired;
                if (inp != null && inp.Commands != null) for (int k = from; k < n; k++) wp.Execute(inp.Commands[k], Data.MoveMap);
                else if (inp != null && from == 0) wp.Execute(new MoveCommand(inp.Move, frameMs / 1000f, NowMs / 1000f), Data.MoveMap);
                c.Walk.Position = wp.Position; c.Walk.Velocity = wp.Velocity; c.Walk.LastCommandTime = wp.LastCommandTime;
            }
            else if (inp != null && inp.Commands != null) for (int k = from; k < n; k++) c.Walk.Execute(inp.Commands[k], Data.MoveMap, bodies);
            else if (inp != null && from == 0) c.Walk.Execute(new MoveCommand(inp.Move, frameMs / 1000f, NowMs / 1000f), Data.MoveMap, bodies);
            c.Position = c.Walk.Position;
        }

        void BuildPhysicsBodies(bool usePrevImmaterial)
        {
            physicsBodies.Clear();
            for (int i = 0; i < Champions.Count; i++)
            {
                var c = Champions[i];
                bool imm = usePrevImmaterial ? c.PrevImmaterial : c.IsImmaterial;
                if (c.Dead || imm || c.PhysicsRadius <= 0f) continue;
                physicsBodies.Add(new PhysicsBody(c.Seat, c.Position, c.PhysicsRadius, c.Mass));
            }
        }

        /// <summary>Retail end-of-frame DynamicCollision pass (#vNb.#b::#h3b -&gt; #j3b -&gt; #k3b): rebuilds the solid-body snapshot from
        /// current post-move positions, solves body push simultaneously for every solid player champion, and clamps any push into
        /// map geometry with MapCollisionRadius + 0.0005f.</summary>
        void ResolveBodyPush()
        {
            for (int i = 0; i < Champions.Count; i++) Champions[i].BuffImmaterial = Buffs.On(Champions[i]).Any(b => b.Def.Immaterial);
            BuildPhysicsBodies(usePrevImmaterial: false);
            if (physicsBodies.Count < 2) return;
            pushedPositions.Clear();
            for (int i = 0; i < Champions.Count; i++)
            {
                var c = Champions[i];
                if (c.Dead || c.IsImmaterial || c.Mass <= 0f || c.PhysicsRadius <= 0f)
                {
                    pushedPositions.Add(c.Position);
                    continue;
                }
                pushedPositions.Add(BodyPush.Resolve(c.Seat, c.Position, c.PhysicsRadius, c.Mass, c.MapRadius, CollisionBits.CharacterDefault, physicsBodies, Data.MoveMap));
            }
            for (int i = 0; i < Champions.Count; i++)
            {
                var c = Champions[i];
                var np = pushedPositions[i];
                if (np.X != c.Position.X || np.Y != c.Position.Y)
                {
                    c.Position = np;
                    c.Walk.Position = np;
                }
            }
        }

        /// <summary>Commands after the press frame (SeatInput.PressCommandIndex), run once the cast stage has started the cast.</summary>
        void WalkAfterCast(SimChampion c, SeatInput inp)
        {
            if (inp == null || inp.Commands == null || !inp.PressCommandIndex.HasValue || inp.PressCommandIndex.Value >= inp.Commands.Count) return;
            if (Positions == PositionSource.External) return;
            int from = Math.Max(0, inp.PressCommandIndex.Value);
            if (c.Dead || c.Motion.Active != null) { AcknowledgeCommands(c, inp, from); return; }   // a dash released this tick holds the hero
            var before = c.Position;
            WalkCommands(c, inp, from, int.MaxValue);
            if (V2.Dist(before, c.Position) > 1e-3f) c.WasMoving = true;
        }

        void TrackDashEnemyTouch(SimChampion mover, Displacement d, Vector2 a, Vector2 b)
        {
            if (dashTouchedEnemy.Contains(d)) return;
            float r = d.Def.Radius > 0 ? d.Def.Radius : mover.SpellRadius;
            foreach (var e in Champions)
            {
                if (e.Team == mover.Team || e.Dead || e.IsUnHitable) continue;
                if (DataHost.Strikes.RetailGeometry.ThickLine(e.PrevPosition, e.SpellRadius, a, b, r, false)
                    || DataHost.Strikes.RetailGeometry.ThickLine(e.Position, e.SpellRadius, a, b, r, false))
                {
                    dashTouchedEnemy.Add(d);
                    return;
                }
            }
        }

        void RemoveDisplacementEntity(SimChampion c)
        {
            if (c.DisplacementEntity != null)
            {
                var o = Objects.FirstOrDefault(x => x.Net == c.DisplacementEntity);
                if (o != null) Kill(o, c.DisplacementNow != null && c.DisplacementNow.Removed ? "displacement:" + c.DisplacementNow.Removal : "displacementEnd");
                else if (World != null) World.Remove(c.DisplacementEntity);
                c.DisplacementEntity = null;
            }
        }


        // ------------------------------------------------------------------ casts
        /// <summary>Retail client intake for a press by champion c now (AbilitySystem.ClientIntake with the champion's current flags).</summary>
        public string ClientIntake(SimChampion c, int slot, bool ex, int tick)
        {
            if (c.Cast == null) return "send";
            bool stunned = c.Flag(StatNames.IsInterrupted) && c.Flag(StatNames.IsMovementImpaired);
            var f = new StatusFlags { Stunned = stunned, Silenced = !stunned && c.IsInterrupted, MovementImpaired = c.IsMovementImpaired,
                MovementControlled = c.MotionFlags.IsMovementControlled, Dead = c.Dead, Energy = c.Energy, WorldMs = NowMs };
            return c.Cast.ClientIntake(slot, ex, tick, f);
        }
        void StepCast(SimChampion c, SeatInput inp)
        {
            if (inp != null && inp.Cancel) c.Pipe.Interrupt(Tick, "cancel");
            if (inp != null && inp.LatencyMs.HasValue) { c.LatencyMs = inp.LatencyMs.Value; var rp = c.Pipe as RetailCastPipeline; if (rp != null) rp.SetLatency(c.LatencyMs); }
            if (inp != null && inp.ClientCastCounter.HasValue)
            {
                int cc = inp.ClientCastCounter.Value;
                if (c.LastClientCastCounter >= 0 && cc > c.LastClientCastCounter && inp.CastSlot > 0)
                {
                    // Do not freeze AimDir/Cursor on the press tick: retail tracks the caster's live aim through the windup and fires
                    // along the release-tick aim (v409 250729-183454 r1 t2911->t2920, r3 t8894->t8903 HookShotExtendedProjectile;
                    // 240724-051532 r1 t3009 HookShotProjectile). Leaving AimDir=(0,0) and Cursor=null makes Release() read c.Aim / c.AimLength.
                    var cp = new CastPress { Slot = inp.CastSlot };
                    c.PressLog.Add(new KeyValuePair<int, CastPress>(Tick, cp));
                    c.Pipe.Press(inp.CastSlot, Tick, 0, 0, false, 0, false);
                    Gap("clientCounterPress");
                }
                c.LastClientCastCounter = Math.Max(c.LastClientCastCounter, cc);
            }
            if (inp != null)
                foreach (var p in inp.Presses)
                {
                    c.PressLog.Add(new KeyValuePair<int, CastPress>(Tick, p));
                    var aim = V2.Len(p.AimDir) > 1e-4f ? V2.Norm(p.AimDir) : c.Aim;
                    c.Pipe.Press(p.Slot, Tick, aim.X, aim.Y, p.Ex, p.ForceAbility, p.Seeded);
                }
            bool stunned = c.Flag(StatNames.IsInterrupted) && c.Flag(StatNames.IsMovementImpaired);
            // CanInterruptOnMove: v410 shows no walk interrupts (DireThorns 28, SeismicShock 20, FireStormWildfire 39 casts the sim cut kept
            // casting in the recording while the player walked), so walking does not interrupt here; the cast pipeline keeps the rule switchable.
            bool moving = false;
            var f = new StatusFlags { Stunned = stunned, Silenced = !stunned && c.IsInterrupted, MovementImpaired = c.IsMovementImpaired,
                MovementControlled = c.MotionFlags.IsMovementControlled, Dead = c.Dead, Moving = moving, Energy = c.Energy, WorldMs = NowMs };
            c.Fields = c.Pipe.Step(Tick, f);
            c.MoveFraction = c.Pipe.MovementFraction;
            DrainCastEvents(c);
            c.PressLog.RemoveAll(kv => kv.Key < Tick - 12);
        }

        void DrainCastEvents(SimChampion c)
        {
            if (c == null || c.Pipe == null) return;
            while (c.EventCursor < c.Pipe.Events.Count)
            {
                var e = c.Pipe.Events[c.EventCursor++];
                string an = e.Ability == null ? null : e.Ability.Name; int aid = e.Ability == null ? 0 : e.Ability.TypeId;
                switch (e.Kind)
                {
                    case CastEventKind.Started:
                        {
                            int i = c.PressLog.FindIndex(kv => kv.Key <= e.Tick);
                            if (i >= 0) { c.CurrentPress = c.PressLog[i].Value; c.PressLog.RemoveRange(0, i + 1); }
                            Emit(SimEventKind.CastStarted, an, aid, c, null);
                            CastTriggeredCarriers(c);
                            { RetailType at; if (Data.Catalog.TryGet(aid, out at) && at.Bool("Dismounts", true) && !at.Bool("IsMountedAbility")) Dismount(c, null); }   // the mount ends on the cast-start tick (v410 Retribution, RevolverShot)
                            break;
                        }
                    case CastEventKind.Released:
                        if (e.EnergyDelta < 0) c.V.DrainEnergy(-e.EnergyDelta); else if (e.EnergyDelta > 0) c.V.GainEnergy(e.EnergyDelta);
                        Emit(SimEventKind.Released, an, aid, c, null, e.EnergyDelta);
                        Release(c, e); break;
                    case CastEventKind.RecastBuffSpawned: RecastBuffSpawned(c, e); break;
                    case CastEventKind.ChannelEnded:
                        if (e.Reason != null)   // interrupted / dead: the channel buff ends with it
                            foreach (var b in Buffs.On(c).Where(x => x.Owner == c && x.Def.Type.Is("Channeling") && !x.Def.DestroyAfterDuration).ToList()) RemoveBuff(b, "Interrupted");
                        break;
                    case CastEventKind.RecastBuffRemoved: RecastBuffRemoved(c, e); break;
                    case CastEventKind.Interrupted: Emit(SimEventKind.Interrupted, an, aid, c, null, 0, e.Reason); Gap("castInterrupted:" + e.Reason + ":" + an); break;
                    case CastEventKind.Rejected:
                        if (e.Reason != null && !e.Reason.StartsWith("seeded:")) { int i = c.PressLog.FindIndex(kv => kv.Key <= e.Tick); if (i >= 0) c.PressLog.RemoveAt(i); }
                        Emit(SimEventKind.Rejected, an, aid, c, null, 0, e.Reason); Gap("castRejected:" + e.Reason + ":" + an); break;
                }
            }
        }

        /// <summary>Route the released cast object by template.</summary>
        void Release(SimChampion c, CastEvent e)
        {
            if (e.CastObject == 0) { Gap("releaseWithoutCastObject:" + e.Ability.Name); return; }
            RetailType t; if (!Data.Catalog.TryGet(e.CastObject, out t)) { Gap("unknownCastObject"); return; }
            var aim = new Vector2(e.AimX, e.AimY); if (V2.Len(aim) < 1e-4f) aim = c.Aim; aim = V2.Norm(aim);
            var p = c.CurrentPress;
            Vector2 cursor = p.Cursor ?? c.Position + aim * c.AimLength;
            Spawn(t, c, e.Ability.TypeId, c.Position, aim, cursor, "CastObject", null);
            foreach (var tr in c.Loadout.Triggers(e.Ability.TypeId)) { if (tr.Target != null && tr.Target.Is("RecastBuff")) continue; Gap("riteTriggerNotExecuted:" + tr.Rite.Name + "." + (tr.Source == null ? "?" : tr.Source.Name)); Emit(SimEventKind.TriggerSkipped, tr.Rite.Name, tr.Rite.Id, c, null); }
        }

        /// <summary>Spawn any object type with the matching component. origin = owner pose (or final StartPosition when
        /// <paramref name="positionIsStart"/> is true, e.g. KitEffectKind.Spawn which already includes SpawnOffset).</summary>
        public SimObject Spawn(RetailType t, SimChampion owner, int abilityType, Vector2 origin, Vector2 aim, Vector2 cursor, string category, SimChampion target,
            bool positionIsStart = false, double? durationOverride = null, Vector2? spawnPos = null, float? health = null, Vector2? aimDir = null,
            EntityId firedFrom = default(EntityId), bool isBounce = false)
        {
            // Recastable cast-object wrappers (Jumong RainOfArrowsRecast -> RainOfArrowsThrow, RainOfArrowStormRecast -> RainOfArrowStormThrow,
            // BlackArrowRecast -> BlackArrow, SteadyShotRecast -> SteadyShot) never reach the wire in retail (0 wire spawns across all v409
            // Jumong recordings); retail directly spawns their inner CastObject on the release tick.
            if (t.Is("Recastable"))
            {
                var inner = t.TypeRef("CastObject");
                if (inner != null && inner.Id != t.Id) return Spawn(inner, owner, abilityType, origin, aim, cursor, category, target, positionIsStart, durationOverride, spawnPos, health, aimDir, firedFrom, isBounce);
            }
            // SingleTarget cast-object wrappers (OtherSideSingleTarget -> OtherSideBuff, SwarmSingleTarget -> Swarm, BarrierSingleTarget -> Barrier,
            // InhibitorsGuardSingleTarget -> InhibitorsGuard, GlacialPrismSingleTarget -> GlacialPrism, TimeTravelSingleTarget -> TimeTravelFly, ...)
            // never reach the wire in retail; they resolve an ally/self target within MaxRange closest to the cursor and apply ApplyBuffType.
            if (t.Is("SingleTarget") && KitRegistry.Get(t.Id) == null) // a kit-scripted SingleTarget (GlacialPrismSingleTargetScript) runs silently below
            {
                var bt = t.TypeRef("ApplyBuffType");
                if (bt != null && bt.Id != t.Id)
                {
                    var picked = target;
                    if (picked == null)
                    {
                        float maxR = t.Single("MaxRange", 15f);
                        float bestD = float.MaxValue;
                        foreach (var ch in Champions)
                        {
                            if (ch.Dead || ch.IsUnHitable || ch.Team != owner.Team) continue;
                            if (maxR > 0 && ch != owner && V2.Dist(ch.Position, owner.Position) > maxR + ch.SpellRadius) continue;
                            float cd = V2.Dist(ch.Position, cursor);
                            if (cd < bestD) { bestD = cd; picked = ch; }
                        }
                        if (picked == null) picked = owner;
                    }
                    if (DisplacementDef.IsDisplacement(bt) && !bt.Is(DisplacementDef.KnockbackId))
                        return Spawn(bt, owner, abilityType, picked.Position, aim, cursor, category, picked);
                    var stEff = owner.Loadout.Effective(t);
                    ApplyBuff(bt, owner, picked, abilityType, t, stEff, "Buff", "ApplyBuffType", durationOverride: durationOverride);
                    return null;
                }
            }
            var eff = owner.Loadout.Effective(t);
            var o = new SimObject { Type = t, Eff = eff, Owner = owner, AbilityType = abilityType, Category = category, SpawnMs = NowMs, Target = target };
            o.Net = NewEntity(t, owner);
            o.Id = o.Net != null ? new EntityId(o.Net.Index, o.Net.Generation) : new EntityId(900 + Objects.Count, 1);
            var ownerId = IdOf(owner);
            Put(o.Net, "Owner", owner.Net); Put(o.Net, "OriginalOwner", owner.Net); Put(o.Net, "Team", owner.Team);
            Put(o.Net, "ServerCreateTime", NowMs / 1000f); if (abilityType != 0) PutType(o.Net, "AbilityType", abilityType);
            if (ProjectileDef.IsProjectileFamily(t))
            {
                var def = ProjectileDef.For(t);
                o.Kind = ObjKind.Projectile;
                if (def.Template == ProjectileTemplate.AOE)
                {
                    o.P = Projectile.SpawnAOE(def, o.Id, ownerId, owner.Team, origin, cursor, NowMs);
                    Put(o.Net, "StartPosition", origin); Put(o.Net, "TargetPosition", cursor); Put(o.Net, "LifeTime", o.P.State.Float("LifeTime"));
                    if (o.Net != null && o.Net.Has("LifeTime")) o.Net.Touch("LifeTime");   // retail sends it on every spawn, also when default (HealingPotion 1437/1437)
                }
                else
                {
                    // Kit-emitted projectile spawns (SimKits KitEffectKind.Spawn) already pass the wire StartPosition (with
                    // SpawnOffset applied, verified by AshkaGate/ThornGate/PearlGate/PestilusGate/EzmoGate/ZanderGate). Adding
                    // SpawnOffset a second time shifted FireStormProjectile (n=365, offY=0.50, 22 early / 0 late hits in 10-replay
                    // audit) and DireThornsProjectile (n=207, offY=0.50, 6 early / 0 late hits) +0.50 m forward, landing 1 tick early
                    // (e.g. v410 261124-055058 r1 +194, r3 +210; v409 250811-052814 r1 +103; 251029-042822 r1 +256, r4 +269).
                    var start = positionIsStart ? origin : origin + aim * def.SpawnOffset.Y + V2.Right(aim) * def.SpawnOffset.X;
                    float range = def.Rule != null && def.Rule.SyncedRange.HasValue ? def.Rule.SyncedRange.Value
                        : eff.IsModified("Range") ? (float)eff.Derived("Range", -def.SpawnOffset.Y) : def.SyncedRange;
                    o.P = Projectile.FromSynced(def, o.Id, ownerId, owner.Team, start, aim, range, NowMs);
                    Put(o.Net, "StartPosition", start); Put(o.Net, "Direction", aim); Put(o.Net, "Range", range);
                    if (!firedFrom.IsNone)
                    {
                        o.P.State["FiredFrom"] = firedFrom;
                        var ffc = ChampionOf(firedFrom);
                        if (ffc != null) Put(o.Net, "FiredFrom", ffc.Net);
                    }
                    if (def.Template == ProjectileTemplate.Bouncing && def.BounceDelay > 0 && isBounce)
                    {
                        o.P.BeginBounceHold(start, aim);
                        Put(o.Net, "IsDelayingBounce", true);
                    }
                }
                o.P.Tick(this);   // spawn tick: age 0
            }
            else if (MeleeDef.IsMelee(t))
            {
                o.Kind = ObjKind.Melee;
                o.M = Melee.Spawn(MeleeDef.For(t), o.Id, ownerId, owner.Team, origin, aim, this);
                if (o.Net != null && o.Net.Has("TargetsHit"))
                    try { o.Net.SetItems("TargetsHit", o.M.TargetsHit.Select(h => GameValue.Create<Gameplay.GameObjects.GameObjectId>(new Gameplay.GameObjects.GameObjectId((uint)h.Index, (byte)h.Generation))).ToArray()); } catch { }
                // hits resolve after the object is registered (KitSpawn) so kit scripts get OnHit on the spawn tick
            }
            else if (ThrowDef.IsThrow(t))
            {
                o.Kind = ObjKind.Throw;
                var def = ThrowDef.For(t);
                o.T = Throw.Spawn(def, o.Id, ownerId, owner.Team, origin, aim, V2.Dist(cursor, origin), Data.StrikeMap, NowMs);
                Put(o.Net, "StartPosition", o.T.StartPosition); Put(o.Net, "TargetPosition", o.T.TargetPosition); Put(o.Net, "Duration", o.T.Duration);
                Put(o.Net, "Position01", o.T.Position01); Put(o.Net, "Position02", o.T.Position02);   // line throws (FireWall 137/137)
                if (eff.Base.HasConst("Radius")) Put(o.Net, "Radius", (float)SafeF(eff, "Radius", def.Radius));
            }
            else if (AreaDef.IsArea(t))
            {
                o.Kind = ObjKind.Area;
                var def = AreaDef.For(t);
                float? r = eff.IsModified("Radius") ? (float?)eff.Single("Radius") : null;
                o.A = new AreaObject(def, o.Id, ownerId, owner.Team, cursor, origin, aim, r, NowMs);
                // Radius synced from the effective constant (the state default can differ from the constant; v410 drills)
                Put(o.Net, "Position", cursor); Put(o.Net, "StartPosition", origin); Put(o.Net, "Direction", aim); Put(o.Net, "Radius", (float)SafeF(eff, "Radius", def.Radius));
            }
            else if (PBAoEDef.IsPBAoE(t))
            {
                o.Kind = ObjKind.PBAoE;
                o.B = new PBAoE(PBAoEDef.For(t), o.Id, ownerId, owner.Team, origin, aim, NowMs);
                Put(o.Net, "Position", origin); Put(o.Net, "Direction", aim);
            }
            else if (DisplacementDef.IsDisplacement(t) && !t.Is(DisplacementDef.KnockbackId))
            {
                o.Kind = ObjKind.Displacement;
                var def = DisplacementDef.For(t);
                var mover = target ?? owner;
                var d = def.Kind == DisplacementKind.Dash
                    ? Displacement.Dash(def, NowMs, mover.Position, cursor)
                    : Displacement.Travel(def, NowMs, mover.Position, cursor, Data.MoveMap, mover.MapRadius, aim);
                d.Id = o.Id; d.Target = IdOf(mover); d.Owner = ownerId; d.Team = owner.Team; d.MoverRadius = mover.MapRadius;
                if (!def.CalculateTargetOnSpawn && def.Kind == DisplacementKind.Travel)
                    d.AimAtRetarget = _ => { d.Cursor = mover.Position + mover.Aim * mover.AimLength; return mover.Aim; };
                o.D = d;
                InstallDisplacement(mover, d, o);
                Put(o.Net, "Target", mover.Net); Put(o.Net, "StartPosition", d.StartPosition); Put(o.Net, "TargetPosition", d.TargetPosition); Put(o.Net, "Duration", d.Duration);
                Put(o.Net, "Direction", d.Direction);   // TravelBuff/Dash wire (ThunderClap 234/234, Spring 449/449, SearingDisplacement 426/426)
                if (def.IsCurveTravel) Put(o.Net, "OneWayTrip", d.OneWayTrip);
            }
            else if (t.Is(BuffCatalog.BuffTemplateId))
            {
                if (t.Is("RecastBuff")) { Kill(o, null, silent: true); return o; }   // the cast pipeline owns RecastBuff windows
                // buff cast object (channel, self buff, recast buff, or clone buff like MirrorImage / ThePrestige): lives on the target/owner
                Kill(o, null, silent: true);
                ApplyBuff(t, owner, target ?? owner, abilityType, t, eff, category, durationOverride: durationOverride, spawnPos: spawnPos, health: health, aimDir: aimDir);
                return o;
            }
            else
            {
                o.Kind = ObjKind.Generic;
                double life = SafeF(eff, "LifeTime", SafeF(eff, "Duration", 0));
                bool kitOwned = life <= 0 && KitRegistry.Get(t.Id) != null;   // kit-owned objects with no lifetime (EvilClutch hand): the kit removes them; 10 s cap
                o.RemoveAtMs = NowMs + (int)Math.Round((kitOwned ? 10.0 : Math.Max(life, 0.034)) * 1000);
                var spawnAt = cursor;
                if (!positionIsStart)
                {
                    // Ground-placed generic cast objects (EvilClutch MinRange 2, Range 9.5; 35/35 retail spawns <= 9.50 m) clamp cursor to [MinRange, MaxRange/Range].
                    double maxR = SafeF(eff, "MaxRange", SafeF(eff, "Range", 0));
                    double minR = SafeF(eff, "MinRange", 0);
                    if (maxR > 0)
                    {
                        var v = spawnAt - origin;
                        float d = V2.Len(v);
                        var dir = d > 1e-4f ? v * (1f / d) : aim;
                        float cd = (float)Math.Max(minR, Math.Min(maxR, d));
                        spawnAt = origin + dir * cd;
                    }
                }
                Put(o.Net, "Position", spawnAt);
                Gap("genericObject:" + t.Name);
                // spawner objects (TrickShotSpawn) and scripted SingleTarget cast objects (GlacialPrismSingleTarget): never reach the wire.
                // When the champion's kit scripts the spawner (TrickShotSpawnScript: StackedDeck + MirrorImage / ThePrestige clone volleys,
                // or GlacialPrismSingleTargetScript: ally-targeted GlacialPrism/IceBlock), run its OnSpawn silently with origin/aim/cursor;
                // otherwise fall back to spawning every Projectile* constant.
                bool isSpawner = t.Consts.Values.Any(cst => cst.ValueType == "GameObjectTypeId" && cst.Owner.IsCharacterPath
                    && cst.Name.StartsWith("Projectile", StringComparison.Ordinal) && t.TypeRef(cst.Name) != null && ProjectileDef.IsProjectileFamily(t.TypeRef(cst.Name)))
                    || (t.Is("SingleTarget") && KitRegistry.Get(t.Id) != null);
                if (isSpawner)
                {
                    if (KitRegistry.Get(t.Id) != null)
                    {
                        o.Silent = true;
                        KitSpawn(o, origin, aim, cursor);
                        if (o.Dead) return o;
                        o.Silent = false;
                    }
                    else
                    {
                        foreach (var cst in t.Consts.Values)
                            if (cst.ValueType == "GameObjectTypeId" && cst.Owner.IsCharacterPath && cst.Name.StartsWith("Projectile", StringComparison.Ordinal))
                            { var pt = t.TypeRef(cst.Name); if (pt != null && ProjectileDef.IsProjectileFamily(pt)) Spawn(pt, owner, abilityType, origin, aim, cursor, "FollowUp", null); }
                        if (o.Net != null && World != null) World.Remove(o.Net);
                        o.Dead = true; return o;
                    }
                }
            }
            Objects.Add(o);
            Emit(SimEventKind.Spawn, t.Name, t.Id, owner, target, 0, null, category, o.Net);
            ApplyRechargeBuff(o);
            // Living summon objects that declare their own RecastAbility + RecastBuff (e.g. Pestilus Queen -> QueenRecastBuff:
            // 187/187 Queen spawns open QueenRecastBuff on the spawn tick and close it on Queen removal if unused).
            // Non-Living objects like Zander PortalArea only grant PortalRecastBuff when an illusion enters (6/6 with IllusionHideBuff).
            if (owner != null && !owner.Dead && t.Is("Living") && !t.Is("Recastable"))
            {
                bool isDirectCastObj = false;
                if (abilityType != 0) { var ad = owner.Lib.Get(abilityType); if (ad != null && ad.CastObject == t.Id) isDirectCastObj = true; }
                if (!isDirectCastObj)
                {
                    var objRecast = RecastSpec.FromObject(t, abilityType);
                    if (objRecast != null && objRecast.BuffType != 0 && objRecast.Trigger != RecastTrigger.Counter)
                    {
                        o.RecastKey = ++nextRecastSourceKey;
                        double? rDur = durationOverride ?? (t.HasConst("Duration") ? (double?)SafeF(eff, "Duration", objRecast.Duration) : null);
                        owner.Cast.OpenRecastWindow(objRecast, Tick, rDur, o.RecastKey, NowMs);
                        DrainCastEvents(owner);
                    }
                }
            }
            KitSpawn(o, origin, aim, cursor);
            if (o.Kind == ObjKind.Melee && o.M != null) foreach (var h in o.M.TargetsHit) Hit(o, ChampionOf(h), o.M.Position);
            // TravelBuff with a Projectile SpellType (Jumong BlackArrow -> BlackArrowProjectile): spawns on the travel's spawn tick
            // (v409 replays: 191/201 at +0 ticks), firing along the caster's aim when TravelTowardsMoveDirection steers the hop separately.
            if (o.Kind == ObjKind.Displacement && t.Is(DisplacementDef.TravelBuffId))
            {
                var st = t.TypeRef("SpellType");
                if (st != null && ProjectileDef.IsProjectileFamily(st))
                {
                    var shotAim = t.Bool("TravelTowardsMoveDirection") && V2.Len(owner.Aim) > 1e-4f ? V2.Norm(owner.Aim) : aim;
                    Spawn(st, owner, abilityType, origin, shotAim, origin + shotAim * owner.AimLength, "FollowUp", null);
                }
            }
            return o;
        }

        /// <summary>Hook-projectile dash (HookShotProjectile / HookShotExtendedProjectile -> DashObject HookShotDash): driven by the
        /// projectile's retail constants (DashObject, DashRangeModifier 0.9, DashDurationModifier 0.6, DashRangeModFailedKnockback 1.7,
        /// DashDurationModFailedKnockback 1.1, KnockbackDurationPerRange 0.11).
        /// Evidence (5 v409 Jamila recordings, 84 HookShotDash spawns):
        ///   - 73 character hits with pull Knockback: dashLen = (dist/2) * DashRangeModifier (TargetPosition median error 0.007 m, p90 0.013 m),
        ///     dashDur = (dist/2) * KnockbackDurationPerRange * DashDurationModifier (median error 0.005 s, p90 0.009 s), using pre-move poses;
        ///     lifetime = Duration + PostWaitTime (0.15 s; p50 +17 ms, p90 +33 ms).
        ///   - 4 hits where knockback did not apply (orbs / unstoppable): DashRangeModFailedKnockback / DashDurationModFailedKnockback (4/4).
        ///   - 7 wall hits: TargetPosition = WallPoint (7/7 within 0.01 m), dashDur = dist * KnockbackDurationPerRange * DashDurationModifier (7/7 exact to 0.01 s).</summary>
        void SpawnHookDash(SimObject proj, SimChampion target, Vector2? wallPoint)
        {
            if (proj == null || proj.Owner == null || proj.Owner.Dead || !proj.Type.HasConst("DashObject")) return;
            var dashType = proj.Type.TypeRef("DashObject");
            if (dashType == null || !DisplacementDef.IsDisplacement(dashType)) return;
            var owner = proj.Owner;
            Vector2 sp = owner.Position;   // TickObject runs before Move: Position == pre-move pose
            Vector2 tp; float dashDur;
            float kbPerRange = proj.Type.Single("KnockbackDurationPerRange", 0.11f);
            if (target != null)
            {
                bool kbOk = target.Motion.Active != null && target.Motion.Active.SpawnMillis == NowMs && target.Motion.Active.Def.Kind == DisplacementKind.Knockback;
                float dist = V2.Dist(sp, target.Position);
                Vector2 dir = dist > 1e-4f ? V2.Norm(target.Position - sp) : (proj.P != null ? proj.P.Direction : owner.Aim);
                float half = dist * 0.5f;
                float rangeMod = kbOk ? proj.Type.Single("DashRangeModifier", 0.9f) : proj.Type.Single("DashRangeModFailedKnockback", 1.7f);
                float durMod = kbOk ? proj.Type.Single("DashDurationModifier", 0.6f) : proj.Type.Single("DashDurationModFailedKnockback", 1.1f);
                tp = sp + dir * (half * rangeMod);
                dashDur = half * kbPerRange * durMod;
            }
            else if (wallPoint.HasValue)
            {
                tp = wallPoint.Value;
                dashDur = V2.Dist(sp, tp) * kbPerRange * proj.Type.Single("DashDurationModifier", 0.6f);
            }
            else return;
            float wireDur = (float)(Math.Floor(dashDur * 100 + 1e-4) / 100);
            var def = DisplacementDef.For(dashType);
            var d = Displacement.FromState(def, NowMs, sp, tp, wireDur > 0 ? wireDur : dashDur);
            var so = new SimObject { Kind = ObjKind.Displacement, Type = dashType, Eff = owner.Loadout.Effective(dashType), Owner = owner, AbilityType = proj.AbilityType, Category = "FollowUp", SpawnMs = NowMs };
            so.Net = NewEntity(dashType, owner);
            so.Id = so.Net != null ? new EntityId(so.Net.Index, so.Net.Generation) : new EntityId(900 + Objects.Count, 1);
            var ownerId = IdOf(owner);
            d.Id = so.Id; d.Target = ownerId; d.Owner = ownerId; d.Team = owner.Team; d.MoverRadius = owner.MapRadius;
            InstallDisplacement(owner, d, so);
            Put(so.Net, "Owner", owner.Net); Put(so.Net, "OriginalOwner", owner.Net); Put(so.Net, "Team", owner.Team);
            Put(so.Net, "ServerCreateTime", NowMs / 1000f); if (proj.AbilityType != 0) PutType(so.Net, "AbilityType", proj.AbilityType);
            Put(so.Net, "Target", owner.Net); Put(so.Net, "StartPosition", sp); Put(so.Net, "TargetPosition", tp);
            Put(so.Net, "Duration", d.Duration); Put(so.Net, "Direction", d.Direction);
            if (target != null) Put(so.Net, "TargetHit", target.Net);
            Objects.Add(so);
            Emit(SimEventKind.Spawn, dashType.Name, dashType.Id, owner, owner, 0, proj.Type.Name, "FollowUp", so.Net);
            KitSpawn(so);
            // Populate script State even when NetworkWorld is off (o.Net == null)
            var ko = KitObjectOf(so);
            if (ko != null)
            {
                ko.State["StartPosition"] = sp; ko.State["TargetPosition"] = tp; ko.State["Duration"] = d.Duration;
                if (target != null) ko.State["TargetHit"] = IdOf(target);
            }
        }

        /// <summary>Ammo reload: an object whose type names a RechargeBuff-derived type in its RechargeBuff constant (RevolverShot,
        /// ArcaneFire, ArcaneBarrage, BladeFlurry_01, BoomstickFireHelper) puts that buff on its owner on its spawn tick; the next shot replaces
        /// it (MaxPerOwnerOnTarget 1), else it ends after Duration. v409: ArcaneFireRecharge 776/776 on the ArcaneFire spawn tick
        /// (240402-050538); RevolverShotRecharge on every RevolverShot/RevolverShotSecond spawn tick.</summary>
        void ApplyRechargeBuff(SimObject o)
        {
            if (o.Owner == null || o.Owner.Dead || !o.Type.HasConst("RechargeBuff")) return;
            var rb = o.Eff != null ? o.Eff.TypeRef("RechargeBuff") : o.Type.TypeRef("RechargeBuff");
            if (rb == null || !rb.Is("RechargeBuff")) return;
            ApplyBuff(rb, o.Owner, o.Owner, o.AbilityType, rb, null, "Buff");
        }

        void InstallDisplacement(SimChampion mover, Displacement d, SimObject o)
        {
            var old = mover.Motion.Active;
            mover.Motion.Add(d);
            if (old != null) RemoveDisplacementEntity(mover);
            mover.DisplacementEntity = o.Net;
            o.Target = mover;
            if (o.Net == null) mover.DisplacementEntity = null;
        }

        Entity NewEntity(RetailType t, SimChampion owner)
        {
            if (World == null || Data.Schema.ByTypeId(t.Id) == null) return null;
            try { return World.Spawn(t, new SpawnParams { Owner = owner == null ? -1 : owner.Seat }); } catch (Exception) { Gap("spawnFailed:" + t.Name); return null; }
        }

        // ------------------------------------------------------------------ objects
        void TickObject(SimObject o)
        {
            if (o.Owner == null) return;
            KitTick(o); if (o.Dead) return;
            switch (o.Kind)
            {
                case ObjKind.Projectile:
                    {
                        bool wasDelaying = o.P.State.Bool("IsDelayingBounce");
                        if (wasDelaying && o.P.Def.BounceDelay > 0 && (NowMs - o.P.SpawnMillis) / 1000f + 1e-4f >= o.P.Def.BounceDelay)
                        {
                            // At the end of BounceDelay (MalevolentSpiritSecond: 184/199 match FiredFrom pose, 124/199 re-aim at target),
                            // update StartPosition to FiredFrom's current pre-move pose and re-aim Direction at the bounce target.
                            var ffc = ChampionOf(o.P.State.Id("FiredFrom"));
                            Vector2 bStart = ffc != null ? ffc.PrevPosition : o.P.StartPosition;
                            Vector2 bDir = o.P.Direction;
                            if (o.Target != null && !o.Target.Dead && !o.Target.IsUnHitable)
                            {
                                var to = o.Target.PrevPosition - bStart;
                                if (V2.Len(to) > 1e-4f) bDir = V2.Norm(to);
                            }
                            o.P.SetBounceLeg(bStart, bDir);
                        }
                        var rm = o.P.Tick(this);
                        if (wasDelaying && !o.P.State.Bool("IsDelayingBounce"))
                        {
                            Put(o.Net, "IsDelayingBounce", false);
                            Put(o.Net, "StartPosition", o.P.StartPosition);
                            Put(o.Net, "Direction", o.P.Direction);
                        }
                        for (; o.PierceSeen < o.P.PierceHits.Count; o.PierceSeen++) Hit(o, ChampionOf(o.P.PierceHits[o.PierceSeen]), o.P.Position);
                        if (rm != null)
                        {
                            bool negated = false;
                            if (rm.Kind == RemovalKind.Hit)
                            {
                                var tgt = ChampionOf(rm.Target);
                                if (Hit(o, tgt, o.P.Position)) { if (tgt != null && tgt.Team != o.Owner.Team) SpawnHookDash(o, tgt, null); }
                                else if (tgt != null) negated = true;
                            }
                            else if (rm.Kind == RemovalKind.Wall) SpawnHookDash(o, null, rm.WallPoint);
                            if (o.P.Def.Template == ProjectileTemplate.AOE) Splash(o, o.P.Position);
                            Kill(o, negated ? "Negated" : rm.Kind.ToString());
                        }
                        else Put(o.Net, "Position", o.P.Position);
                        break;
                    }
                case ObjKind.Melee: if (o.M.Tick(this)) Kill(o, "lifetime"); break;
                case ObjKind.Throw:
                    {
                        var l = o.T.Tick(this);
                        if (l == null) break;
                        foreach (var h in l.Affected) Hit(o, ChampionOf(h.Target), l.Target, h.Relation);
                        if (l.FollowUp != null) Spawn(l.FollowUp, o.Owner, o.AbilityType, l.FollowUpPosition, l.FollowUpDirection, l.FollowUpPosition, "FollowUp", null);
                        Kill(o, "landed");
                        break;
                    }
                case ObjKind.Area:
                    {
                        var r = o.A.Tick(this, NowMs + frameMs);
                        if (r == null) { Kill(o, "removed"); break; }
                        foreach (var h in r.Affected) Hit(o, ChampionOf(h.Target), o.A.Position, h.Relation);
                        if (r.Removed) Kill(o, "removed");
                        break;
                    }
                case ObjKind.PBAoE:
                    {
                        var r = o.B.Tick(this);
                        if (r == null) { Kill(o, "removed"); break; }
                        foreach (var h in r.Affected) Hit(o, ChampionOf(h.Target), o.B.Position, h.Relation);
                        if (r.Removed) Kill(o, "removed");
                        break;
                    }
                case ObjKind.Displacement:
                    if (o.Target != null && o.Target.DisplacementEntity != o.Net && o.Net != null) Kill(o, "replaced");
                    break;
                case ObjKind.Generic:
                    if (NowMs >= o.RemoveAtMs || (o.HostObject != null && o.HostObject.Dead)) Kill(o, o.HostObject != null && o.HostObject.Dead ? "targetDied" : "lifetime");
                    break;
            }
        }

        /// <summary>AOE projectile landing: every enemy within Radius + SpellCollisionRadius of the landing point.</summary>
        void Splash(SimObject o, Vector2 at)
        {
            float r = (float)SafeF(o.Eff, "Radius", 1);
            foreach (var c in Champions)
            {
                if (c.Dead || c.IsUnHitable) continue;
                if (V2.Dist(c.PrevPosition, at) <= r + c.SpellRadius) Hit(o, c, at, c == o.Owner ? Relation.Self : c.Team == o.Owner.Team ? Relation.Allies : Relation.Enemies);
            }
        }

        void Kill(SimObject o, string why, bool silent = false)
        {
            if (o.Dead) return;
            o.Dead = true;
            if (o.Kind == ObjKind.Displacement && o.Target != null && o.D != null && o.Target.Motion.Active == o.D)
            {
                o.D.Remove(why == "DashHit" ? DataHost.Movement.RemovalReason.Hit : DataHost.Movement.RemovalReason.External);
                o.Target.Motion.Clear();
                if (o.Target.DisplacementEntity == o.Net) o.Target.DisplacementEntity = null;
            }
            if (!silent && o.RecastKey != 0 && o.Owner != null) { o.Owner.Cast.CloseRecastByKey(o.RecastKey, Tick, why ?? "removed"); DrainCastEvents(o.Owner); }
            if (!silent && o.Kind == ObjKind.Projectile && o.Owner != null && !o.Owner.Dead && o.AbilityType != 0
                && why != "removed" && why != "interrupted" && why != "Negated" && why != "Destroyed")
            {
                o.Owner.Cast.NotifyRemoval(o.AbilityType, Tick, NowMs);
                DrainCastEvents(o.Owner);
            }
            if (!silent) KitRemoved(o, why);
            if (o.Net != null && World != null) World.Remove(o.Net, silent ? null : RemovalPayloadFor(o, why));
            if (!silent) Emit(SimEventKind.Remove, o.Type.Name, o.Type.Id, o.Owner, o.Target, 0, why, o.Category, o.Net);
        }

        // ------------------------------------------------------------------ hits
        static readonly string[] SkipBuffConsts = { "Duplicate", "Catalyst", "Pixie", "Inventory", "Breastplate", "Resilience", "SlideBuff", "Recast", "Trigger" };

        /// <summary>Resolve one contact of object o with champion target: damage (shield first) / heal / shield, energy credit,
        /// buffs named by the object's GameObjectTypeId constants, knockback displacement. Returns false if target is null or hit was negated.</summary>
        bool Hit(SimObject o, SimChampion target, Vector2 source, Relation? rel = null)
        {
            if (target == null) return false;
            var owner = o.Owner;
            var r = rel ?? (target == owner ? Relation.Self : target.Team == owner.Team ? Relation.Allies : Relation.Enemies);
            // counters (HOST-CONTRACT OnNegated): a direct hit (melee, projectile, melee-attack dash) on a target holding a counter buff is negated
            if (r == Relation.Enemies && IsDirectHit(o)) { var counter = CounterBuff(target, owner); if (counter != null) { Negate(counter, o, target, source); return false; } }
            if (KitHit(o, target, source)) return true;            // a kit script owns this object's hit
            var eff = o.Eff;
            double gain = SafeF(eff, "EnergyGain", 0);
            bool landed = false;
            if (r == Relation.Enemies)
            {
                double dmg = SafeF(eff, "Damage", 0);
                if (dmg > 0) { double dealt = DealDamage(target, dmg, DamageKind.Direct, owner, o.Type, o.AbilityType, gain, o.Type.Name, null); landed = true; HolderHit(target, owner, o, dealt, source); }
                else { if (gain > 0) owner.V.GainEnergy(gain); Emit(SimEventKind.Hit, o.Type.Name, o.Type.Id, owner, target, 0); }
                if (o.Type.Name.StartsWith("PrismaticStrike", StringComparison.Ordinal) && owner.Cast.Charged != null) owner.Cast.AddChargedProgress(Tick, owner.Cast.Charged.TickTime / 2);
                if (owner.Cast.Charged == null && eff.Base.HasConst("Rage") && owner.V.MaxRage > 0) owner.V.AddRage(eff.Int("Rage", 0));
                if (!target.Dead && !target.IsUnHitable)
                {
                    var spec = KnockbackRules.ForHit(o.Type, b => Buffs.On(owner).Any(x => x.Def.Type.Is(b.Id)), b => Buffs.On(target).Any(x => x.Def.Type.Is(b.Id)),
                        (t, n) => t.HasConst(n) ? owner.Loadout.Effective(t).Float(n, 0) : (double?)null);
                    if (spec != null) Knockback(o, target, spec, source);
                }
            }
            else
            {
                double heal = SafeF(eff, "Healing", 0); if (r == Relation.Self && eff.Base.HasConst("SelfHealing")) heal = SafeF(eff, "SelfHealing", heal);
                double shield = SafeF(eff, "ShieldAmount", SafeF(eff, "ShieldValue", 0));
                if (heal > 0) { double h = HealChampion(target, heal, owner); if (r != Relation.Self && gain > 0) owner.V.GainEnergy(gain); Emit(SimEventKind.Heal, o.Type.Name, o.Type.Id, owner, target, h); landed = true; }
                if (shield > 0) { target.V.AddShield(shield); landed = true; }
            }
            if (landed) owner.Cast.NotifyHit(o.AbilityType, Tick, 1);      // cooldown booster, hit-triggered recast windows
            // rite triggers on this object or its ability: a trigger constant with the same name as an object constant replaces it
            // (SoulEssence DebuffType -> SoulEssenceSpellPanic); others whose rite belongs to the ability are applied on hit
            var riteOver = new Dictionary<string, RetailType>(); var riteTrig = new Dictionary<string, RiteEffect>();
            foreach (var tr in owner.Loadout.Triggers(o.Type.Id).Concat(o.AbilityType != 0 ? owner.Loadout.Triggers(o.AbilityType) : Enumerable.Empty<RiteEffect>()))
            {
                if (tr.Source == null || tr.Target == null || !tr.Target.Is(BuffCatalog.BuffTemplateId) || tr.Target.Is("RecastBuff")) continue;
                if (o.Type.HasConst(tr.Source.Name)) riteOver[tr.Source.Name] = tr.Target;
                else if (o.Type.Consts.Values.Any(x => x.ValueType == "GameObjectTypeId" && x.Owner.IsCharacterPath && o.Type.TypeRef(x.Name) != null && BuffCatalog.Specializes(tr.Target, o.Type.TypeRef(x.Name)))) continue;
                else if (!riteOver.ContainsKey("+" + tr.Rite.Name + tr.Source.Name)) { riteOver["+" + tr.Rite.Name + tr.Source.Name] = tr.Target; riteTrig["+" + tr.Rite.Name + tr.Source.Name] = tr; }
            }
            string relS = r == Relation.Self ? "self" : r == Relation.Allies ? "ally" : "enemy";
            foreach (var kv in riteOver.Where(x => x.Key.StartsWith("+")).ToList())
            {
                var bd = Data.Buffs.Get(kv.Value.Id); if (bd == null) continue;
                if (Data.Buffs.IsHostile(bd) != (r == Relation.Enemies)) continue;
                Gap("riteTriggerOnHit:" + kv.Key.Substring(1) + "->" + kv.Value.Name);
                ApplyBuff(kv.Value, owner, target, o.AbilityType, o.Type, eff, "Buff", null, riteTrig.ContainsKey(kv.Key) ? riteTrig[kv.Key] : null);
            }
            // buff applications of the hitting object (Effects.ApplicationsFor: recipient, trigger, condition, duration source)
            foreach (var app in Data.Buffs.ApplicationsFor(o.Type))
            {
                if (!app.Applies || app.IsKnockback) continue;
                if (!(app.Unconditional || app.Condition == ApplyCondition.TargetHasBuff)) continue;
                if (app.Trigger == ApplyTrigger.OnCast || app.Trigger == ApplyTrigger.OnTargetCast || app.Trigger == ApplyTrigger.OnExpire || app.Trigger == ApplyTrigger.OnThreshold) continue;
                var bt = app.BuffType; if (bt == null || bt.Is("RecastBuff") || DisplacementDef.IsDisplacement(bt)) continue;
                RiteEffect specTrig = null;
                RetailType over; if (riteOver.TryGetValue(app.ConstName, out over)) { bt = over; Gap("riteTriggerReplaced:" + app.ConstName + "->" + over.Name); }
                else
                {   // a triggered type that specialises the applied one (SoulEssenceSpellPanic for SpellPanic) replaces it
                    var specE = owner.Loadout.AllTriggers.FirstOrDefault(x => BuffCatalog.Specializes(x.Target, bt));
                    if (specE != null) { Gap("riteTriggerSpecialised:" + bt.Name + "->" + specE.Target.Name); bt = specE.Target; specTrig = specE; }
                }
                if (GatedOff(o.Type, bt)) continue;
                if (app.Recipient == Recipient.Owner) { if (o.OwnerApplied.Add(bt.Id)) ApplyBuff(bt, owner, owner, o.AbilityType, o.Type, eff, "Buff", app.ConstName, specTrig, app); continue; }
                if (app.Recipient == Recipient.HitAllyAndOwner)
                {
                    if (relS != "ally") continue;
                    ApplyBuff(bt, owner, target, o.AbilityType, o.Type, eff, "Buff", app.ConstName, specTrig, app);
                    if (o.OwnerApplied.Add(bt.Id)) ApplyBuff(bt, owner, owner, o.AbilityType, o.Type, eff, "Buff", app.ConstName, specTrig, app);
                    continue;
                }
                if (!BuffCatalog.Admits(app.Recipient, relS)) continue;
                if (app.Condition == ApplyCondition.TargetHasBuff && !Buffs.On(target).Any(b => b.Def.Id == bt.Id)) continue;
                // repeated pulses of one channel: buffs with their own Ticks (AstralBuff DoT) land once per target, others (Slow) every pulse
                if (o.Category == "Pulse") { var bd2 = Data.Buffs.Get(bt.Id); if (bd2 != null && bd2.HasTicks && !o.OwnerApplied.Add(bt.Id * 31 + 1000003 * (target.Seat + 1))) continue; }
                ApplyBuff(bt, owner, target, o.AbilityType, o.Type, eff, "Buff", app.ConstName, specTrig, app);
            }
            return true;
        }

        /// <summary>All damage goes through Vitals (shield first, recovery ceiling, no clamp at 0); DestroyOnDamage buffs break.</summary>
        /// <summary>Kit assemblies whose scripts still multiply damage/heals by hand (the host fold is skipped for their effects). Drop a name
        /// once its kit removes the manual multiplier.</summary>
        public static readonly HashSet<string> KitsWithOwnModifiers = new HashSet<string>(StringComparer.Ordinal) { };
        double DealDamage(SimChampion target, double amount, DamageKind kind, SimChampion attacker, object source, int originType, double energyGain, string label, string note, bool modifiers = true)
        {
            if (target == null || target.V.IsDead || amount <= 0) return 0;
            if (kind == DamageKind.Direct || kind == DamageKind.Periodic) { var bi = source as BuffInstance; if (bi != null && DamageResolver.ShieldBypassSources.Contains(bi.Def.Name)) kind = DamageKind.BypassShield; }
            if (modifiers && kind != DamageKind.Pure) amount *= HitModifiers.Factor(false, attacker == null ? null : Buffs.On(attacker), Buffs.On(target));   // Effects modifier fold
            var res = target.V.TakeDamage(amount, kind, NowMs / 1000.0, attacker, originType);
            if (res.Total > 0) { var evs = new List<BuffEvent>(); Buffs.OnDamage(target, res.Total, evs); HandleList(evs, null, null); }
            if (res.Total > 0 && attacker != null && attacker != target && attacker.Team != target.Team) Dismount(target, attacker);
            if (attacker != null) { attacker.DamageDone += res.Total; if (energyGain > 0) attacker.V.GainEnergy(energyGain); }
            var rt = source as RetailType; var bb = source as BuffInstance;
            Emit(SimEventKind.Hit, label, rt != null ? rt.Id : bb != null ? bb.Def.Id : 0, attacker, target, res.Total, note);
            return res.Total;
        }
        /// <summary>Enemy damage on a mounted champion: the mount buff (MountSpeed carrier, MountBuff) ends and its BuffType (Slow) lands from the
        /// attacker for SlowDuration with SlowFactor (MountBuff: Slow 3 s x0.5). v410: the 11 dismounts with a same-tick Slow on the rider
        /// (of 124 MountBuff removals; the rest are casts) are hits (261124-053721 TrickShot, 261124-060238 Splinter, 261124-055058 ToxicBolt).</summary>
        void Dismount(SimChampion target, SimChampion attacker)
        {
            // attacker null = own cast (Ability.Dismounts): no slow
            foreach (var b in Buffs.On(target).ToList())
            {
                if (!b.Alive || !b.Def.Type.HasConst("MountSpeed")) continue;
                var mt = b.Def.Type; var evs = new List<BuffEvent>();
                Buffs.Remove(b, RemoveReason.External, evs); HandleList(evs, null, null);
                var slow = mt.TypeRef("BuffType"); double dur = mt.Float("SlowDuration", 0);
                if (attacker != null && slow != null && dur > 0) ApplyBuff(slow, attacker, target, 0, mt, null, "Buff", durationOverride: dur, slowFactor: mt.Float("SlowFactor", 0.5));
            }
        }
        double HealChampion(SimChampion target, double amount, SimChampion healer, bool modifiers = true)
        {
            if (target == null) return 0;
            if (modifiers) amount *= HitModifiers.Factor(true, healer == null ? null : Buffs.On(healer), Buffs.On(target));
            double h = target.V.Heal(amount); if (healer != null) healer.HealingDone += h; return h;
        }

        /// <summary>Cast-triggered carriers (CastTriggeredEffect: SpellPanic): when the carrier's target starts a cast, the carried buff
        /// (Panic) is applied with the carrier applier's duration and the carrier is consumed.</summary>
        void CastTriggeredCarriers(SimChampion c)
        {
            foreach (var b in Buffs.On(c).ToList())
            {
                if (!b.Alive) continue;
                bool fired = false;
                foreach (var app in Data.Buffs.ApplicationsFor(b.Def.Type))
                {
                    if (app.Trigger != ApplyTrigger.OnTargetCast || !app.Applies) continue;
                    string src; double dur = Data.Buffs.ResolveDuration(app, b.Applier, out src);
                    var owner = b.Owner as SimChampion ?? c;
                    ApplyBuff(app.BuffType, owner, c, b.AbilityType, b.Applier ?? b.Def.Type, owner.Loadout.Effective(b.Applier ?? b.Def.Type), "Buff", app.ConstName, null, app, dur);
                    fired = true;
                }
                if (fired) { Gap("castTriggeredCarrier:" + b.Def.Name); RemoveBuff(b, "Triggered"); }
            }
        }

        // ------------------------------------------------------------------ recast windows (cast pipeline events)
        void RecastBuffSpawned(SimChampion c, CastEvent e)
        {
            if (e.BuffType == 0) return;
            RetailType bt; if (!Data.Catalog.TryGet(e.BuffType, out bt)) return;
            var ent = NewEntity(bt, c);
            Put(ent, "Owner", c.Net); Put(ent, "Target", c.Net); Put(ent, "Team", c.Team); Put(ent, "Duration", (float)e.Duration); Put(ent, "ServerCreateTime", NowMs / 1000f);
            Put(ent, "RecastSlotId", e.Slot - 1); if (e.RecastAbility != 0) PutType(ent, "RecastAbility", e.RecastAbility); if (e.Ability != null) PutType(ent, "AbilityType", e.Ability.TypeId);
            string key = c.Seat + ":" + e.Slot + ":" + e.BuffType;
            Entity old; if (recastEntities.TryGetValue(key, out old) && old != null && World != null) World.Remove(old);
            recastEntities[key] = ent;
            Emit(SimEventKind.Spawn, bt.Name, bt.Id, c, c, e.Duration, e.Reason, "Buff", ent);
        }
        void RecastBuffRemoved(SimChampion c, CastEvent e)
        {
            string key = c.Seat + ":" + e.Slot + ":" + e.BuffType;
            Entity ent; if (!recastEntities.TryGetValue(key, out ent)) return;
            recastEntities.Remove(key);
            if (ent != null && World != null) World.Remove(ent);
            RetailType bt; Data.Catalog.TryGet(e.BuffType, out bt);
            Emit(SimEventKind.Remove, bt == null ? "?" : bt.Name, e.BuffType, c, c, 0, e.Reason, "Buff", ent);
        }

        /// <summary>Environment rules the sim runs itself: sudden death ticks (Pure damage) while a SuddenDeathDebuff lives.</summary>
        void StepEnvironment()
        {
            StepShields();
            foreach (var kv in suddenDeath.ToList())
            {
                if (!kv.Key.Alive) { suddenDeath.Remove(kv.Key); continue; }
                int n = kv.Value.Advance(frameMs / 1000.0);
                var t = kv.Key.Target as SimChampion;
                for (int i = 0; i < n && t != null; i++) DealDamage(t, kv.Value.TickDamage, DamageKind.Pure, null, kv.Key, kv.Key.Def.Id, 0, kv.Key.Def.Name, "suddenDeath");
            }
        }

        /// <summary>A buff constant gated by a False bool constant naming it (Sunlight.IsSunbathSpell False gates SunbathBuff).</summary>
        static bool GatedOff(RetailType obj, RetailType buff)
        {
            foreach (var c in obj.Consts.Values)
            {
                if (c.ValueType != "Bool" || !c.Name.StartsWith("Is", StringComparison.Ordinal) || !c.Owner.IsCharacterPath) continue;
                var stem = c.Name.Substring(2).Replace("Spell", "");
                if (stem.Length >= 4 && buff.Name.StartsWith(stem, StringComparison.Ordinal) && !obj.Bool(c.Name)) return true;
            }
            return false;
        }

        /// <summary>Follow-up spell of an ended displacement (Dash SpellType, e.g. RetributionChannel): buff on the owner or spawned object.</summary>
        void FollowUp(RetailType t, SimChampion owner, SimChampion mover)
        {
            if (t.Is(BuffCatalog.BuffTemplateId)) ApplyBuff(t, owner, owner, 0, null, owner.Loadout.Effective(t), "FollowUp");
            else Spawn(t, owner, 0, mover.Position, owner.Aim, mover.Position + owner.Aim * owner.AimLength, "FollowUp", null);
        }

        /// <summary>Knockback of one enemy hit from Movement.KnockbackRules (carrier, push direction by template, input influence).</summary>
        void Knockback(SimObject o, SimChampion target, KnockbackSpec spec, Vector2 source)
        {
            if (spec == null || spec.Type == null) return;
            var hit = new KnockbackHit { TargetPos = target.Position, OwnerPos = o.Owner.Position, OwnerAim = o.Owner.Aim, InputDirection = target.LastInput, MovementSpeed = (float)target.MovementSpeed };
            if (o.Kind == ObjKind.Projectile && o.P != null) hit.SourceDirection = o.P.Direction;
            else if (o.Kind == ObjKind.Melee && o.M != null) hit.SourceDirection = o.M.Direction;
            else if (o.Kind == ObjKind.Displacement && o.Owner.DisplacementNow != null) hit.SourceDirection = o.Owner.DisplacementNow.Direction;
            if (o.Kind == ObjKind.Throw && o.T != null) hit.SourceCenter = o.T.TargetPosition;
            else if (o.Kind == ObjKind.Area && o.A != null) hit.SourceCenter = o.A.Position;
            else if (o.Kind == ObjKind.PBAoE && o.B != null) hit.SourceCenter = o.B.Position;
            else if (o.Kind == ObjKind.Generic) hit.SourceCenter = source;
            var d = KnockbackRules.Create(spec, hit, NowMs);
            InstallKnockback(o.Owner, target, spec.Type, d, o.AbilityType, spec.CanCastAbilities, o.Type.Name);
        }

        void InstallKnockback(SimChampion owner, SimChampion target, RetailType kbType, Displacement d, int abilityType, bool canCast = true, string sourceName = null)
        {
            // BuffResistanceFlags immunity (e.g. RookBall BuffResistance=5, BuffResistanceFlags=19351 vs Knockback ResistanceTypeFlag=2, ResistanceValue=0).
            int kbFlag = kbType.Enum("ResistanceTypeFlag").Value;
            if (kbFlag != 0)
            {
                float kbVal = kbType.Single("ResistanceValue", 0);
                var act = target.Motion.Active;
                if (act != null && !act.Removed && (act.Def.Type.Enum("BuffResistanceFlags").Value & kbFlag) != 0 && act.Def.Type.Single("BuffResistance", 0) > kbVal) return;
                foreach (var b in Buffs.On(target))
                    if ((b.Def.Type.Enum("BuffResistanceFlags").Value & kbFlag) != 0 && b.Def.Type.Single("BuffResistance", 0) > kbVal) return;
            }
            var so = new SimObject { Kind = ObjKind.Displacement, Type = kbType, Eff = owner.Loadout.Effective(kbType), Owner = owner, AbilityType = abilityType, Category = "Knockback", SpawnMs = NowMs };
            so.Net = NewEntity(kbType, owner); so.Id = so.Net != null ? new EntityId(so.Net.Index, so.Net.Generation) : new EntityId(950, 1);
            d.Id = so.Id; d.Target = IdOf(target); d.Owner = IdOf(owner); d.Team = owner.Team; d.MoverRadius = target.MapRadius;
            d.InterruptsTarget = x => target.Pipe.Current != null;
            float dur = (float)(Math.Floor(d.Duration * 100 + 1e-4) / 100);
            Put(so.Net, "Target", target.Net); Put(so.Net, "Owner", owner.Net); Put(so.Net, "Team", owner.Team); Put(so.Net, "TargetPosition", d.TargetPosition);
            Put(so.Net, "Duration", dur); Put(so.Net, "ServerCreateTime", NowMs / 1000f); if (abilityType != 0) PutType(so.Net, "AbilityType", abilityType);
            { float lf = d.LerpFactor != 0 ? d.LerpFactor : kbType.Single("LerpFactor", 0); if (so.Net != null && so.Net.Has("LerpFactor")) { Put(so.Net, "LerpFactor", lf); so.Net.Touch("LerpFactor"); } }
            InstallDisplacement(target, d, so);
            target.Pipe.Interrupt(Tick, "knockback");
            Objects.Add(so);
            Emit(SimEventKind.Spawn, kbType.Name, kbType.Id, owner, target, 0, sourceName, "Knockback", so.Net);
        }

        /// <summary>Buff application with the duration resolved through the loadout (applier constants named by CC kind).</summary>
        BuffInstance ApplyBuff(RetailType bt, SimChampion owner, SimChampion target, int abilityType, RetailType applier, EffectiveType applierEff, string category, string constName = null,
            RiteEffect trigger = null, BuffApplication app = null, double? durationOverride = null, double? slowFactor = null, int? stacks = null,
            Vector2? spawnPos = null, float? health = null, Vector2? aimDir = null)
        {
            var bd = Data.Buffs.Get(bt.Id); if (bd == null) { Gap("notABuff:" + bt.Name); return null; }
            double dur = 0;
            var own = owner.Loadout.Effective(bt);
            bool fromApp = false;
            if (durationOverride.HasValue) { dur = durationOverride.Value; fromApp = true; }
            else if (app != null && app.BuffType != null && app.BuffType.Id == bt.Id)
            {
                if (app.DurationFrom == DurationFrom.SourceConst && app.DurationConst != null && applierEff != null) { dur = applierEff.Float(app.DurationConst, app.Duration); fromApp = dur > 0; }
                else if (app.DurationFrom == DurationFrom.BuffDuration) { dur = own.Float("Duration", bd.Duration); fromApp = true; }
            }
            if (fromApp) { }
            else if (bd.HasOwnDuration || applier == null || applier == bt) dur = own.Float("Duration", bd.Duration);
            else
            {
                dur = bd.Duration;
                var names = new List<string>();
                if (constName != null) { names.Add(constName.Replace("Type", "Duration")); names.Add(constName + "Duration"); }
                names.AddRange(BuffCatalog.DurationNames(bd));
                bool found = false;
                foreach (var n in names) { RetailConst c; if (applier.TryConst(n, out c)) { double v = applierEff.Float(n, 0); if (v > 0) { dur = v; found = true; break; } } }
                if (!found && dur <= 0)
                {   // fallbacks: the trigger's own *Duration parameter, the applier's Duration, its only other *Duration constant
                    var tp = trigger == null ? null : trigger.Parameters.FirstOrDefault(x => x.Name.EndsWith("Duration") && x.ValueType == "Float");
                    if (tp != null) dur = trigger.Rite.Float(tp.Name, 0);
                    if (dur <= 0 && applier.HasConst("Duration")) dur = applierEff.Float("Duration", 0);
                    if (dur <= 0) { var only = applier.Consts.Values.Where(x => x.ValueType == "Float" && x.Owner.IsCharacterPath && x.Name.EndsWith("Duration") && x.Name != "Duration").ToList(); if (only.Count == 1) dur = applierEff.Float(only[0].Name, 0); }
                }
            }
            if (bt.Is("RecastBuff")) { Gap("recastBuffFromObject:" + bt.Name); return null; }   // the cast pipeline owns RecastBuff windows
            if (dur <= 0 && category == "Buff" && bd.DestroyAfterDuration) { Gap("buffWithoutDuration:" + bt.Name); return null; }
            if (stacks.HasValue && bd.MaxStacks > 0) stacks = Math.Min(stacks.Value, bd.MaxStacks);
            var evs = new List<BuffEvent>();
            double? hasteFactor = null; bool gradualHaste = false;
            if (owner != null && bt.HasConst("UpgradeSkating"))
            {
                int skId = bt.TypeId("UpgradeSkating");
                if (skId != 0 && owner.Loadout.Has(skId))
                {
                    var sk = Data.Catalog.Get(skId);
                    if (sk != null && sk.HasConst("HasteFactor")) { hasteFactor = sk.Float("HasteFactor", 0); gradualHaste = true; }
                }
            }
            var inst = Buffs.Apply(new ApplyRequest { Def = bd, Target = target, Owner = owner, AbilityType = abilityType, Applier = applier == bt ? null : applier, Duration = dur, SlowFactor = slowFactor, HasteFactor = hasteFactor, GradualHaste = gradualHaste, Stacks = stacks }, evs);
            HandleList(evs, owner, category, spawnPos, health, aimDir);
            if (inst != null) initialDuration[inst] = inst.Duration;
            return inst;
        }
        readonly Dictionary<BuffInstance, double> initialDuration = new Dictionary<BuffInstance, double>();
        int nextBuffLocalId;

        void HandleBuffEvents(SimChampion owner, string category)
        {
            var copy = buffEvents.ToList(); buffEvents.Clear();
            HandleList(copy, owner, category);
        }

        void HandleList(List<BuffEvent> evs, SimChampion owner, string category, Vector2? spawnPos = null, float? health = null, Vector2? aimDir = null)
        {
            foreach (var ev in evs.ToList())
            {
                var b = ev.Buff; var target = b.Target as SimChampion; var bowner = b.Owner as SimChampion;
                switch (ev.Kind)
                {
                    case BuffEventKind.Spawned:
                        {
                            var o = new SimObject { Kind = ObjKind.Buff, Type = b.Def.Type, Owner = bowner ?? owner, Buff = b, Target = target, AbilityType = b.AbilityType, Category = category ?? "Buff", SpawnMs = NowMs };
                            o.Net = NewEntity(b.Def.Type, o.Owner);
                            o.Id = o.Net != null ? new EntityId(o.Net.Index, o.Net.Generation) : new EntityId(2000 + ++nextBuffLocalId, 1);
                            if (o.Net != null)
                            {
                                Put(o.Net, "Target", target == null ? null : target.Net); Put(o.Net, "Owner", bowner == null ? null : bowner.Net); Put(o.Net, "Team", bowner == null ? (target == null ? 0 : target.Team) : bowner.Team);
                                Put(o.Net, "Duration", (float)b.Duration); Put(o.Net, "ServerCreateTime", (float)b.CreateTime); if (b.AbilityType != 0) PutType(o.Net, "AbilityType", b.AbilityType);
                                if (b.Stacks > 1) Put(o.Net, "Stacks", b.Stacks); if (b.Def.Type.Is("Slow")) Put(o.Net, "SlowFactor", (float)b.SlowFactor);
                                if (spawnPos.HasValue) { Put(o.Net, "SpawnPosition", spawnPos.Value); Put(o.Net, "Position", spawnPos.Value); }
                                if (health.HasValue) { Put(o.Net, "Health", health.Value); Put(o.Net, "MaxHealth", health.Value); }
                                if (aimDir.HasValue && V2.Len(aimDir.Value) > 1e-4f) Put(o.Net, "AimDirection", V2.Norm(aimDir.Value));
                                // spawn-parity fields: Direction (Panic: away from the owner; others: the owner's aim), same-named constants
                                // of the applier or the buff (FlyingStun FlyDuration/FlyHeight 285/285, BurrowAlternate DescentDuration 290/290)
                                if (o.Net.Has("Direction") && target != null)
                                {
                                    var dir = b.Def.Type.Is("Panic") && bowner != null && bowner != target ? V2.Norm(target.Position - bowner.Position) : (bowner ?? target).Aim;
                                    Put(o.Net, "Direction", dir); o.Net.Touch("Direction");
                                }
                                foreach (var fname in new[] { "FlyDuration", "FlyHeight", "DescentDuration" })
                                {
                                    if (!o.Net.Has(fname)) continue;
                                    double v = b.Applier != null && b.Applier.HasConst(fname) ? (bowner != null ? SafeF(bowner.Loadout.Effective(b.Applier), fname, 0) : b.Applier.Float(fname)) : b.Def.Type.Float(fname, 0);
                                    if (v != 0) { Put(o.Net, fname, (float)v); o.Net.Touch(fname); }
                                }
                            }
                            buffObjects[b] = o;
                            Emit(SimEventKind.Spawn, b.Def.Name, b.Def.Id, o.Owner, target, b.Duration, null, o.Category, o.Net);
                            if (b.Def.Name == "SuddenDeathDebuff") suddenDeath[b] = SuddenDeathTicker.FromRetail(b.Def.Type);
                            // Buffs that declare their own RecastAbility + RecastBuff (InfestingBuff -> RecastBuff 54/54, BrainBug -> BrainBugRecastBuff,
                            // WrathOfTheTiger -> RecastBuff, JawsBuff -> JawsRecastBuff) open their recast window on spawn and close it on removal.
                            if (o.Owner != null && !o.Owner.Dead)
                            {
                                bool isDirectCastObj = false;
                                if (b.AbilityType != 0) { var ad = o.Owner.Lib.Get(b.AbilityType); if (ad != null && ad.CastObject == b.Def.Id) isDirectCastObj = true; }
                                if (!isDirectCastObj)
                                {
                                    var bRecast = RecastSpec.FromObject(b.Def.Type, b.AbilityType);
                                    if (bRecast != null && bRecast.BuffType != 0 && bRecast.Trigger != RecastTrigger.Counter)
                                    {
                                        o.RecastKey = ++nextRecastSourceKey;
                                        double? bDur = b.Duration > 0 ? (double?)b.Duration : null;
                                        o.Owner.Cast.OpenRecastWindow(bRecast, Tick, bDur, o.RecastKey, NowMs);
                                        DrainCastEvents(o.Owner);
                                    }
                                }
                            }
                            KitBuffSpawned(b, o, spawnPos, aimDir);
                            break;
                        }
                    case BuffEventKind.Refreshed:
                        { SimObject o; if (buffObjects.TryGetValue(b, out o)) Put(o.Net, "Duration", (float)b.Duration); break; }
                    case BuffEventKind.Removed:
                        {
                            counterRecastOpened.Remove(b);
                            SimObject o; if (!buffObjects.TryGetValue(b, out o)) break;
                            buffObjects.Remove(b);
                            if (o.RecastKey != 0 && o.Owner != null) { o.Owner.Cast.CloseRecastByKey(o.RecastKey, Tick, ev.Reason.ToString()); DrainCastEvents(o.Owner); }
                            string kr; KitBuffRemoved(b, removalReasons.TryGetValue(b, out kr) ? kr : ev.Reason.ToString());
                            if (o.Net != null && World != null) World.Remove(o.Net, BuffRemovalPayload(b, ev));
                            Emit(SimEventKind.Remove, b.Def.Name, b.Def.Id, o.Owner, target, 0, ev.Reason.ToString(), o.Category, o.Net);
                            break;
                        }
                    case BuffEventKind.Tick:
                        {
                            if (target == null || KitOwnsBuff(b)) break;   // kit-scripted buffs (Ignite) emit their own ticks
                            if (PulseTick(b)) break;                       // channel / aura / beam on its owner hits around it
                            if (b.Def.Damage > 0)
                            {
                                if (target == bowner) { Gap("selfDamageTickSkipped:" + b.Def.Name); break; }
                                var amount = DamageResolver.TickAmount(b.Def, bowner != null ? bowner.Loadout.Effective(b.Def.Type).Float("Damage", b.Def.Damage) : b.Def.Damage);
                                DealDamage(target, amount, DamageKind.Periodic, bowner, b, b.AbilityType, 0, b.Def.Name, "tick");
                            }
                            else if (b.Def.Healing > 0)
                            {
                                var h = HealChampion(target, DamageResolver.TickAmount(b.Def, b.Def.Healing), bowner);
                                Emit(SimEventKind.Heal, b.Def.Name, b.Def.Id, bowner, target, h, "tick");
                            }
                            break;
                        }
                }
            }
        }

        // ------------------------------------------------------------------ network
        void WriteNetwork()
        {
            foreach (var c in Champions)
            {
                var e = c.Net; if (e == null) continue;
                Put(e, "Health", Tenth(c.Health)); Put(e, "MaxHealth", (float)c.V.MaxHealth); Put(e, "MaxRecoveryHealth", Tenth(c.V.MaxRecoveryHealth));
                Put(e, "Energy", (float)c.Energy); Put(e, "Shield", Tenth(c.Shield));
                if (c.Cast.Charged != null) { Put(e, "Rage", c.Fields.Rage ? 1 : 0); Put(e, "RageTickTimer", c.Fields.RageTickTimer); }
                else if (c.V.MaxRage > 0) { Put(e, "Rage", c.V.Rage); Put(e, "RageTickTimer", (float)c.V.RageTickTimer); } Put(e, "MovementSpeed", (float)c.MovementSpeed);
                Put(e, "IsDead", c.Dead); Put(e, "IsMovementImpaired", c.IsMovementImpaired); Put(e, "IsInterrupted", c.IsInterrupted); Put(e, "IsRotationImpaired", c.IsRotationImpaired);
                c.BuffUnHitable = Buffs.On(c).Any(b => b.Def.UnHitable);
                c.BuffImmaterial = Buffs.On(c).Any(b => b.Def.Immaterial);
                Put(e, "IsUnHitable", c.IsUnHitable); Put(e, "IsImmaterial", c.IsImmaterial); Put(e, "IsTravelling", c.MotionFlags.IsTravelling);
                Put(e, "IsMovementControlled", c.MotionFlags.IsMovementControlled);
                var f = c.Fields;
                Put(e, "IsCasting", f.IsCasting); Put(e, "IsPostCasting", f.IsPostCasting); Put(e, "CastingAbilityIsCasting", f.CastingAbilityIsCasting);
                Put(e, "CastingAbilityIsPostCasting", f.CastingAbilityIsPostCasting); Put(e, "CastingAbilityIndex", f.CastingAbilityIndex);
                PutType(e, "CastingAbilityType", f.CastingAbilityType); Put(e, "CastingAbilityCastTime", f.CastingAbilityCastTime);
                Put(e, "CastingAbilityPostCastTime", f.CastingAbilityPostCastTime); Put(e, "AbilityCastCount", f.AbilityCastCount);
                Put(e, "AimDirection", c.Aim); Put(e, "Damage", (float)c.DamageDone); Put(e, "Healing", (float)c.HealingDone);
                // movement / input echo (specs/feel.md): retail sends these every tick
                Put(e, "LastCommandTime", c.Walk.LastCommandTime); Put(e, "Velocity", c.Walk.Velocity); Put(e, "InputDirection", c.Walk.InputDirection);
                Put(e, "Friction", c.Walk.Friction); Put(e, "Acceleration", c.Walk.Acceleration);
                if (c.LastClientCastCounter >= 0) Put(e, "LastClientCastCounter", c.LastClientCastCounter);
                if (c.LatencyMs >= 0) Put(e, "Latency", c.LatencyMs / 1000f);
                var bits = NetworkMovementBits(c.Position, out int n);
                e.SetComponentPayload(bits, n);
            }
        }

        /// <summary>Constant through the loadout; constants that are not plain floats (curves, malformed rows) read as the default.</summary>
        static double SafeF(EffectiveType e, string name, double def) { try { return e.Float(name, def); } catch (FormatException) { return def; } }

        /// <summary>Vitals wire rule: Health / recovery ceiling / Shield truncated to 0.1.</summary>
        static float Tenth(double v) { return (float)(Math.Floor(v * 10 + 1e-6) / 10); }

        /// <summary>NetworkMovement tail: IsInLineOfSight=1, HasPosition=1, X, Y as raw float32 (Net/COMPONENTS.md).</summary>
        public static byte[] NetworkMovementBits(Vector2 p, out int bits)
        {
            var w = new BitWriter(16);
            w.WriteBool(true); w.WriteBool(true);
            w.Write(BitConverter.ToUInt32(BitConverter.GetBytes(p.X), 0), 32);
            w.Write(BitConverter.ToUInt32(BitConverter.GetBytes(p.Y), 0), 32);
            bits = w.Length; return w.ToArray();
        }

        public static void Put(Entity e, string name, object v)
        {
            if (e == null || !e.Has(name)) return;
            var f = e.Field(name);
            try
            {
                switch (f.ValueType)
                {
                    case GameValueType.Float: e.Set(name, Convert.ToSingle(v)); break;
                    case GameValueType.Int: case GameValueType.Byte: case GameValueType.Short: case GameValueType.Long: e.Set(name, Convert.ToInt32(v)); break;
                    case GameValueType.Bool: e.Set(name, v is bool ? (bool)v : Convert.ToInt32(v) != 0); break;
                    case GameValueType.Vector2: e.Set(name, (Vector2)v); break;
                    case GameValueType.GameObjectId: e.Set(name, v as Entity); break;
                }
            }
            catch (Exception) { }
        }
        public static void PutType(Entity e, string name, int typeId)
        {
            if (e == null || !e.Has(name)) return;
            try { if (typeId == 0) e.Set(name, e.Field(name).Default); else e.SetTypeId(name, typeId); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ host helpers
        /// <summary>Snapshot for one client (adds the client view on first use).</summary>
        public Snapshot Snapshot(int clientId)
        {
            if (World == null) return null;
            var c = World.Clients.FirstOrDefault(x => x.Id == clientId) ?? World.AddClient(clientId);
            return World.BuildSnapshot(c);
        }
    }
}
