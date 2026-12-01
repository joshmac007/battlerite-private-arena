// Data-driven displacement component: Dash (1976537500), TravelBuff (282682464), Knockback (39) / KnockbackWallEffect.
// One shared motion rule (specs/movement.md section 3):
//     u = clamp01((worldAge - PreWaitTime) / Duration);  desired = P0 + (TargetPosition - P0) * Curve(u)
//     pos(k) = map.Move(pos(k-1), pos(k-1) + desired(k) - desired(k-1))
// removal on the first tick with age >= Duration + PostWaitTime (or StoppedAge + PostWaitTime after a ForcedStop),
// character flags per phase from (Pre|Post)DashOptions / (Pre|Post)TravelOptions, newest displacement on a target wins.
// Every number comes from retail constants (Gameplay.go.bin) through DataHost.Data; curves through the retail sampler.
using System;
using System.Collections.Generic;
using DataHost.Components;
using MathCore;

namespace DataHost.Movement
{
    public enum DisplacementKind { Dash, Travel, Knockback }

    /// <summary>Battlerite/Enums TravelOptions (shared by DashOptions and TravelOptions).</summary>
    [Flags]
    public enum TravelOptions
    {
        None = 0, IgnoreWalls = 1, Immaterial = 2, Interrupted = 4, InvisibleHud = 8, InvisibleModel = 16,
        Invulnerable = 32, LockRotations = 64, Unhittable = 128
    }

    public enum MotionPhase { PreWait, Moving, PostWait, Removed }

    public enum RemovalReason { None, Expired, Replaced, Hit, Blocked, External }

    /// <summary>Retail removal payload keys (movement.md section 3).</summary>
    public static class RemovalPayload
    {
        /// <summary>Duration expired on a DestroyAfterDuration object (every expired Knockback, Retribution, PrismaticStrike).</summary>
        public const int Expired = -1194366619;
        /// <summary>Dash hit a character and stopped (MoltenFist).</summary>
        public const int DashHit = -462451296;
        /// <summary>Blocked by a spell collider (Intervene).</summary>
        public const int Blocked = 1826388739;
    }

    /// <summary>Character states a displacement drives while it holds the character.</summary>
    public struct MotionFlags
    {
        public bool Active;
        public bool IsTravelling, IsMovementControlled, IsMovementImpaired, IsInterrupted, IsImmaterial, IsUnHitable,
                    IsRotationImpaired, IsHudInvisible, IsModelInvisible, IsInvulnerable;
        /// <summary>Character CollisionFlags while held (HighBlock only under IgnoreWalls, else the character's own flags).</summary>
        public int CollisionFlags;
        public override string ToString()
        {
            return (IsTravelling ? "T" : "-") + (IsMovementControlled ? "C" : "-") + (IsMovementImpaired ? "M" : "-") + (IsInterrupted ? "I" : "-") +
                   (IsImmaterial ? "m" : "-") + (IsUnHitable ? "U" : "-") + (IsRotationImpaired ? "R" : "-") + " cf" + CollisionFlags;
        }
    }

    /// <summary>Per-object exception (the bespoke residue listed in movement.md section 7). Everything else is data.</summary>
    public sealed class DisplacementRule
    {
        public string Name, Note;
        public bool Modeled = true;
        /// <summary>On character contact: ForcedStop=True, StoppedAge=age, hold pose, remove after PostWaitTime (Intervene, DragonPalm).</summary>
        public bool ForcedStopOnContact;
        /// <summary>On character contact: remove this tick with payload DashHit (MoltenFist).</summary>
        public bool RemoveOnContact;
        /// <summary>On contact or wall: hold pose but keep the object until Duration (DestroyAfterDuration + UsePostCastOnWallHit: Retribution, PrismaticStrike).</summary>
        public bool HoldUntilDuration;
        /// <summary>Contact includes allies (Intervene targets allies and enemies).</summary>
        public bool ContactAllies;
        /// <summary>Objects spawned on contact (by name): e.g. MoltenFistLaunch on the dasher and the source Knockback on the enemy.</summary>
        public string[] SpawnOnContact = new string[0];
        /// <summary>Target follows a moving object (SpiritGuide/SoulTransfer recast): the host re-sends TargetPosition; not modeled beyond that.</summary>
        public bool MovingTarget;
        /// <summary>SunriseFly IsReturnTrip second leg (not modeled).</summary>
        public bool ReturnTrip;
        /// <summary>The object ends at Duration although the type declares a PostWaitTime (Rook's Rush / RookBall: v409 synced-Duration
        /// relative removal ages, Rush 0/237 at +6..7 ticks, modal +1; RookBall 2/55, RookBallLast 0/23; DragonPalm by contrast 41/136 at +6..7).</summary>
        public bool NoPostWait;
    }

    public static class DisplacementRules
    {
        static readonly Dictionary<string, DisplacementRule> byName = new Dictionary<string, DisplacementRule>(StringComparer.Ordinal);
        public static IEnumerable<DisplacementRule> All { get { return byName.Values; } }
        public static void Register(DisplacementRule r) { byName[r.Name] = r; }
        public static DisplacementRule For(string name) { DisplacementRule r; return byName.TryGetValue(name, out r) ? r : null; }

        static DisplacementRules()
        {
            foreach (var n in new[] { "Intervene", "InterveneExtended" })
                Register(new DisplacementRule { Name = n, ForcedStopOnContact = true, ContactAllies = true,
                    Note = "UseMinRange clamp [DashMinRange 4, Range 6] and Duration*D/Range come from data; ForcedStop on enemy contact, ally favor on ally contact without stopping; spell-collider block (payload 1826388739) is an external event." });
            Register(new DisplacementRule { Name = "Crusade", ContactAllies = true,
                Note = "EX Intervene piercing dash; ally favor on ally contact, piercing damage/slow on enemies." });
            Register(new DisplacementRule { Name = "DragonPalm", ForcedStopOnContact = true, SpawnOnContact = new[] { "DragonPalmKnockbackWall" },
                Note = "ForcedStop on hit, spawns its KnockbackType (DragonPalmKnockbackWall) on the enemy." });
            foreach (var n in new[] { "MoltenFist", "MoltenFistMachPunch" })
                Register(new DisplacementRule { Name = n, RemoveOnContact = true, SpawnOnContact = new[] { "MoltenFistLaunch@owner", "Knockback" },
                    Note = "Removed on first champion hit (payload -462451296); MoltenFistLaunch rebound on the dasher, 0.55 s Knockback on the enemy." });
            foreach (var n in new[] { "Rush", "RookBall", "RookBallLast" })
                Register(new DisplacementRule { Name = n, NoPostWait = true, Note = "Removed at Duration; PostWaitTime 0.2 is not held (v409 removal ages)." });
            Register(new DisplacementRule { Name = "Retribution", HoldUntilDuration = true, Note = "Stops on contact/terrain, removal still at Duration (DestroyAfterDuration)." });
            Register(new DisplacementRule { Name = "PrismaticStrike", HoldUntilDuration = true, RemoveOnContact = false, Note = "As Retribution; curve starts slightly negative (data)." });
            foreach (var n in new[] { "ThunderClap", "ThunderSlam", "LawBringerLeap" })
                Register(new DisplacementRule { Name = n, Note = "MaxRange 0: hop in place (TargetPosition = P0); only the client HeightCurve animates." });
            foreach (var n in new[] { "SpiritGuideRecastMoveBuff", "SoulTransferRecastMoveBuff" })
                Register(new DisplacementRule { Name = n, MovingTarget = true, Modeled = false, Note = "Travel to a moving object: TargetPosition re-sent while moving; path is not the fixed-target formula." });
            Register(new DisplacementRule { Name = "SunriseFly", ReturnTrip = true, Modeled = false, Note = "IsReturnTrip second leg not modeled; first leg = data (retarget at PreWait end)." });
            Register(new DisplacementRule { Name = "RootClawKnockback", Modeled = false, Note = "Pull with LerpBetweenCurves(ForceCurve, ForceCurve2, synced LerpFactor); fits only part of the data." });
        }
    }

    /// <summary>Everything a displacement object needs from its retail type, resolved once.</summary>
    public sealed class DisplacementDef
    {
        public const int DashId = 1976537500, TravelBuffId = 282682464, KnockbackId = 39;
        public RetailType Type; public string Name; public DisplacementKind Kind;
        public float Duration, Range, DashMinRange, PreWaitTime, PostWaitTime, MinRange, MaxRange, MinDuration;
        public bool UseMinRange, UseDistanceFraction, CalculateTargetOnSpawn, SetPositionOnTravelEnd, DestroyAfterDuration,
                    UsePostCastOnWallHit, IsPiercing, LerpBetweenCurves, IsCurveTravel;
        public TravelOptions PreOptions, Options, PostOptions;
        public MotionCurve Curve, Curve2;
        /// <summary>The object's own MapCollisionRadius state (Dash MapCollision component) and SpellCollision Radius / EnemyRadius / ForwardRange.</summary>
        public float ObjectMapRadius, Radius, EnemyRadius, ForwardRange;
        public int InterruptType;
        public DisplacementRule Rule;

        static readonly Dictionary<int, DisplacementDef> cache = new Dictionary<int, DisplacementDef>();

        /// <summary>
        /// Curve-driven travel buffs that inherit directly from Buff (40) instead of TravelBuff (282682464):
        /// identified generically by constant PositionCurve + states TargetPosition and OneWayTrip
        /// (Gameplay.go.bin: CelestialSplit, ExtendedCelestialSplit, CelestialRift — the only 3 across all 711 Buff types).
        /// Evidence (550 v410+v409 replay instances across 133 recordings + retail client #f.#bt / #f.#lf / #f.#5o::#Oo IL):
        ///   - Target: StartPosition = owner pos at spawn, distance clamped to [MinRange, MaxRange] along cursor/aim direction;
        ///     Aim vs (TP-SP) p50 0.19 deg, p90 0.45 deg; if PointInsideMap(SP, TP) is true and circle collides, AimAssistance.MoveCircleFromCollision
        ///     pushes TP out of the edge (explaining 10.36-10.55 m outliers); if PointInsideMap(SP, TP) is false, OneWayTrip = false (550/550 exact:
        ///     525/525 OneWayTrip=true inside map, 25/25 OneWayTrip=false outside map / inside obstacle).
        ///   - Duration: MinimumDuration + (MaxDuration - MinimumDuration) * clamp01(|TP-SP| / MaxRange) (550/550 match wire floor(pred*100)/100,
        ///     signed wire-pred in [-0.0099, +0.0001]; server uses the unquantized value internally: removal tick exact 518/525 one-way, 25/25 return trip).
        ///   - Path: linear PositionCurve (GUID 20d443cee5344a65a757e8259faabe71) SP->TP over [0, Duration]; when OneWayTrip=false, returns TP->SP
        ///     over [Duration, 2*Duration]; moves on the removal tick to the final point; ignores input (Velocity 0, LastCommandTime keeps advancing).
        ///     Per-tick residual across 9,383 ticks: p50 6.0 mm, p90 14.8 mm.
        ///   - Flags: IsTravelling, IsMovementImpaired, IsInterrupted, IsUnHitable, IsImmaterial, IsHudInvisible, IsModelInvisible (never IsMovementControlled
        ///     or IsRotationImpaired); CollisionFlags = 0 (None, 548/548: crosses low walls freely, 109/109).
        /// </summary>
        public static bool IsCurveTravelBuff(RetailType t)
        {
            RetailState tp, ow;
            return t.Is(40) && t.HasConst("PositionCurve") && t.TryState("TargetPosition", out tp) && t.TryState("OneWayTrip", out ow);
        }

        public static bool IsDisplacement(RetailType t) { return t.Is(DashId) || t.Is(TravelBuffId) || t.Is(KnockbackId) || t.Is("KnockbackWallEffect") || IsCurveTravelBuff(t); }

        public static DisplacementDef For(RetailType t)
        {
            DisplacementDef d;
            if (cache.TryGetValue(t.Id, out d)) return d;
            bool curveTravel = IsCurveTravelBuff(t);
            d = new DisplacementDef { Type = t, Name = t.Name, IsCurveTravel = curveTravel };
            d.Kind = t.Is(DashId) ? DisplacementKind.Dash : (t.Is(TravelBuffId) || curveTravel) ? DisplacementKind.Travel : DisplacementKind.Knockback;
            d.Duration = curveTravel ? t.Single("MaxDuration", t.Single("Duration", 0)) : t.Single("Duration", 0);
            d.Range = t.Single("Range", 0); d.DashMinRange = t.Single("DashMinRange", 0);
            d.UseMinRange = t.Bool("UseMinRange"); d.PreWaitTime = (d.Kind == DisplacementKind.Knockback || curveTravel) ? 0 : t.Single("PreWaitTime", 0);
            d.PostWaitTime = (d.Kind == DisplacementKind.Knockback || curveTravel) ? 0 : t.Single("PostWaitTime", 0);
            d.MinRange = t.Single("MinRange", 0); d.MaxRange = t.Single("MaxRange", 0);
            d.MinDuration = curveTravel ? t.Single("MinimumDuration", t.Single("MinDuration", 0)) : t.Single("MinDuration", 0);
            d.UseDistanceFraction = curveTravel || t.Bool("UseDistanceFraction"); d.CalculateTargetOnSpawn = curveTravel || t.Bool("CalculateTargetOnSpawn", true);
            d.SetPositionOnTravelEnd = curveTravel || t.Bool("SetPositionOnTravelEnd", true); d.DestroyAfterDuration = t.Bool("DestroyAfterDuration");
            d.UsePostCastOnWallHit = t.Bool("UsePostCastOnWallHit"); d.IsPiercing = t.Bool("IsPiercing"); d.LerpBetweenCurves = t.Bool("LerpBetweenCurves");
            if (d.Kind == DisplacementKind.Dash)
            { d.PreOptions = Opt(t, "PreDashOptions"); d.Options = Opt(t, "DashOptions"); d.PostOptions = Opt(t, "PostDashOptions"); }
            else if (curveTravel)
            { d.Options = TravelOptions.Immaterial | TravelOptions.Interrupted | TravelOptions.InvisibleHud | TravelOptions.InvisibleModel | TravelOptions.Unhittable; }
            else if (d.Kind == DisplacementKind.Travel)
            { d.PreOptions = Opt(t, "PreTravelOptions"); d.Options = Opt(t, "TravelOptions"); d.PostOptions = Opt(t, "PostTravelOptions"); }
            d.Curve = MotionCurve.For(t, d.Kind == DisplacementKind.Knockback ? "ForceCurve" : "PositionCurve");
            if (d.LerpBetweenCurves) d.Curve2 = MotionCurve.For(t, "ForceCurve2");
            RetailState s;
            d.ObjectMapRadius = t.TryState("MapCollisionRadius", out s) ? (float)s.DefaultFloat : 0.6f;
            d.Radius = t.Single("Radius", 0);
            d.EnemyRadius = t.Single("EnemyRadius", 0);
            d.ForwardRange = t.Single("ForwardRange", 0);
            d.InterruptType = t.Enum("InterruptType").Value;
            d.Rule = DisplacementRules.For(t.Name);
            cache[t.Id] = d;
            return d;
        }

        static TravelOptions Opt(RetailType t, string name) { return (TravelOptions)t.Enum(name).Value; }

        /// <summary>Shape value at u (identity when the type has no curve). LerpBetweenCurves: lerp(Curve, Curve2, lerp).</summary>
        public float Shape(float u, float lerp)
        {
            float f = Curve != null ? Curve.Sample(u) : u;
            if (Curve2 != null) f += (Curve2.Sample(u) - f) * lerp;
            return f;
        }

        /// <summary>Dash: fixed Range, or clamp(D, DashMinRange, Range) with UseMinRange. Travel: clamp(D, MinRange, MaxRange) (MaxRange 0 = in place).</summary>
        public float ClampDistance(float cursorDistance)
        {
            if (Kind == DisplacementKind.Dash) return UseMinRange ? Math.Max(DashMinRange, Math.Min(Range, cursorDistance)) : Range;
            if (Kind == DisplacementKind.Travel) return MaxRange <= 0 ? 0 : Math.Max(MinRange, Math.Min(MaxRange, cursorDistance));
            return cursorDistance;
        }

        /// <summary>Dash UseMinRange: Duration*D/Range. Curve-travel buff (MinimumDuration/MaxDuration): lerp(MinDuration, Duration, clamp01(D/MaxRange))
        /// (550/550 CelestialSplit/ExtendedCelestialSplit/CelestialRift match wire floor(pred*100)/100). TravelBuff UseDistanceFraction:
        /// lerp(MinDuration, Duration, clamp01((D-MinRange)/(MaxRange-MinRange))).</summary>
        public float DurationFor(float distance)
        {
            if (Kind == DisplacementKind.Dash) return UseMinRange && Range > 0 ? Duration * distance / Range : Duration;
            if (Kind == DisplacementKind.Travel && IsCurveTravel && MaxRange > 0)
            {
                float f = Math.Max(0, Math.Min(1, distance / MaxRange));
                return MinDuration + (Duration - MinDuration) * f;
            }
            if (Kind == DisplacementKind.Travel && UseDistanceFraction && MaxRange > MinRange)
            {
                float f = Math.Max(0, Math.Min(1, (distance - MinRange) / (MaxRange - MinRange)));
                return MinDuration + (Duration - MinDuration) * f;
            }
            return Duration;
        }

        public TravelOptions OptionsFor(MotionPhase p) { return p == MotionPhase.PreWait ? PreOptions : p == MotionPhase.PostWait ? PostOptions : Options; }
    }

    public struct DisplacementStep
    {
        public Vector2 Position;
        public bool WallHit, Remove;
        public RemovalReason Reason;
        public MotionPhase Phase;
        public MotionFlags Flags;
        /// <summary>Wire fields that changed this tick (TargetPosition/Direction/Duration after a retarget).</summary>
        public bool TargetChanged;
    }

    /// <summary>One live displacement object (Dash / TravelBuff / Knockback) moving one character.</summary>
    public sealed class Displacement
    {
        // ---- tunables decided by MovementGate (see outputs/Data host - movement gate.json)
        /// <summary>Default character MapCollisionRadius (Character state 0.6). Champions override it (0.5/0.55/0.6/0.7): set <see cref="MoverRadius"/>.</summary>
        public static float CharacterRadius = 0.6f;
        public static WallResponse DashWalls = WallResponse.Slide, TravelWalls = WallResponse.Slide, KnockbackWalls = WallResponse.Slide;
        /// <summary>Dash map sweeps use the dash object's own MapCollisionRadius instead of the character's.</summary>
        public static bool DashUsesObjectRadius;
        /// <summary>On the ForcedStop tick the step is still taken (true) or the pose is held from the previous tick (false).</summary>
        public static bool StepOnStopTick = true;
        /// <summary>The tick on which age first reaches Duration still reports the moving-phase flags (gate: false, the arrival tick already shows PostWait flags).</summary>
        public static bool ArrivalTickIsMoving = false;
        /// <summary>Whether the character still takes the curve step on the tick the object is removed (removal is checked before motion when false).</summary>
        public static bool DashStepsOnRemovalTick = false, TravelStepsOnRemovalTick = true, KnockbackStepsOnRemovalTick = true;

        public readonly DisplacementDef Def;
        public EntityId Id, Target, Owner;
        public int Team, SpawnMillis;
        public Vector2 StartPosition, TargetPosition, Direction;
        public float Duration, LerpFactor;
        public bool ForcedStop; public float StoppedAge;
        public bool Retargeted;
        /// <summary>Curve-travel buffs (CelestialSplit/CelestialRift): true = one-way SP->TP over Duration; false = round-trip SP->TP->SP over 2*Duration
        /// (set to false when TP is outside the playable map, 550/550 replay instances).</summary>
        public bool OneWayTrip = true;
        /// <summary>CalculateTargetOnSpawn False: raw cursor at spawn; the target is recomputed from it at the end of PreWait.</summary>
        public Vector2 Cursor;
        /// <summary>Optional aim source for the PreWait-end retarget (current aim direction); null = keep the spawn direction.</summary>
        public Func<Displacement, Vector2?> AimAtRetarget;
        /// <summary>Optional hook deciding IsInterrupted for knockbacks (InterruptType vs the target's current cast).</summary>
        public Func<Displacement, bool> InterruptsTarget;
        public MotionPhase Phase = MotionPhase.PreWait;
        public RemovalReason Removal;
        public bool Removed { get { return Phase == MotionPhase.Removed; } }
        public int CharacterFlags = CollisionBits.CharacterDefault;
        /// <summary>The moved character's own MapCollisionRadius state (gate: per-champion radius matches wall slides, 0.6 does not).</summary>
        public float MoverRadius = CharacterRadius;

        bool started, holding, stopApplied; Vector2 prevDesired; float lastAge = -1, holdAge;
        /// <summary>The curve point reached on the last moving tick (P0 + (TP - P0) * Curve(u)).</summary>
        public Vector2 Desired { get { return prevDesired; } }

        Displacement(DisplacementDef def) { Def = def; }

        public float WorldAge(int nowMillis) { return (nowMillis - SpawnMillis) / 1000f; }

        // ------------------------------------------------------------------ creation
        /// <summary>Seed from synced state (replay or a host that already decided the target): P0 is taken at motion start.</summary>
        public static Displacement FromState(DisplacementDef def, int nowMillis, Vector2 characterPos, Vector2 targetPosition, float duration)
        {
            var d = new Displacement(def) { SpawnMillis = nowMillis, StartPosition = characterPos, TargetPosition = targetPosition, Duration = duration, Cursor = targetPosition, prevDesired = characterPos };
            d.Direction = V2.Norm(new Vector2(targetPosition.X - characterPos.X, targetPosition.Y - characterPos.Y));
            return d;
        }

        /// <summary>Dash from the caster's pose toward the cursor (Range or UseMinRange clamp, Duration rule). Not wall-clamped.</summary>
        public static Displacement Dash(DisplacementDef def, int nowMillis, Vector2 pos, Vector2 cursor)
        {
            var dir = V2.Norm(new Vector2(cursor.X - pos.X, cursor.Y - pos.Y));
            float D = def.ClampDistance(V2.Dist(cursor, pos));
            var d = FromState(def, nowMillis, pos, new Vector2(pos.X + dir.X * D, pos.Y + dir.Y * D), def.DurationFor(D));
            d.Direction = dir; d.Cursor = cursor;
            return d;
        }

        /// <summary>TravelBuff: CalculateTargetOnSpawn → clamp now; otherwise TargetPosition = raw cursor until the PreWait-end retarget.</summary>
        public static Displacement Travel(DisplacementDef def, int nowMillis, Vector2 pos, Vector2 cursor)
        {
            return Travel(def, nowMillis, pos, cursor, null, CharacterRadius, null);
        }

        /// <summary>TravelBuff / curve-travel buff creation with optional map landing validation (used by curve-travel buffs for edge push-out and OneWayTrip).</summary>
        public static Displacement Travel(DisplacementDef def, int nowMillis, Vector2 pos, Vector2 cursor, IMovementMap map, float moverRadius, Vector2? fallbackDir)
        {
            var delta = new Vector2(cursor.X - pos.X, cursor.Y - pos.Y);
            var dir = V2.Len(delta) > 1e-4f ? V2.Norm(delta) : (fallbackDir.HasValue && V2.Len(fallbackDir.Value) > 1e-4f ? V2.Norm(fallbackDir.Value) : new Vector2(1, 0));
            Displacement d;
            if (def.CalculateTargetOnSpawn)
            {
                float D = def.ClampDistance(V2.Dist(cursor, pos));
                var tp = new Vector2(pos.X + dir.X * D, pos.Y + dir.Y * D);
                bool oneWay = true;
                if (def.IsCurveTravel && map != null)
                {
                    oneWay = map.AdjustLanding(pos, moverRadius, CollisionBits.CharacterDefault, ref tp);
                    D = V2.Dist(pos, tp);
                }
                d = FromState(def, nowMillis, pos, tp, def.DurationFor(D));
                d.OneWayTrip = oneWay;
            }
            else d = FromState(def, nowMillis, pos, cursor, def.Duration);
            d.Direction = dir; d.Cursor = cursor; d.MoverRadius = moverRadius;
            return d;
        }

        /// <summary>Knockback: TargetPosition = P + pushDir * range (source KnockbackRange), Duration = source KnockbackDuration. Not wall-clamped.</summary>
        public static Displacement Knockback(DisplacementDef def, int nowMillis, Vector2 pos, Vector2 pushDir, float range, float duration, float lerpFactor = 0)
        {
            var dir = V2.Norm(pushDir);
            var d = FromState(def, nowMillis, pos, new Vector2(pos.X + dir.X * range, pos.Y + dir.Y * range), duration);
            d.Direction = dir; d.LerpFactor = lerpFactor;
            return d;
        }

        /// <summary>Push direction: away from the hit source (impact point / projectile position), or toward it for pulls.</summary>
        public static Vector2 PushDirection(Vector2 source, Vector2 target, bool pull)
        {
            var v = pull ? new Vector2(source.X - target.X, source.Y - target.Y) : new Vector2(target.X - source.X, target.Y - source.Y);
            return V2.Norm(v);
        }

        /// <summary>Recompute TargetPosition/Direction/Duration from <paramref name="pos"/> (PreWait end, CalculateTargetOnSpawn False).</summary>
        public void Retarget(Vector2 pos, Vector2 cursor, Vector2? aimDir)
        {
            var dir = aimDir.HasValue ? V2.Norm(aimDir.Value) : V2.Norm(new Vector2(cursor.X - pos.X, cursor.Y - pos.Y));
            float D = Def.ClampDistance(V2.Dist(cursor, pos));
            TargetPosition = new Vector2(pos.X + dir.X * D, pos.Y + dir.Y * D);
            Direction = dir; Duration = Def.DurationFor(D); Retargeted = true;
        }

        // ------------------------------------------------------------------ external events
        /// <summary>Character contact on a ForcedStop dash: ForcedStop=True, StoppedAge = age now; hold pose; removal after PostWaitTime.</summary>
        public void Stop(int nowMillis)
        {
            if (ForcedStop) return;
            ForcedStop = true; StoppedAge = WorldAge(nowMillis) - Def.PreWaitTime; holding = !StepOnStopTick; holdAge = StoppedAge;
        }

        /// <summary>Hold the pose but keep the object until Duration (Retribution-style contact/wall stop).</summary>
        public void Hold(int nowMillis) { holding = true; holdAge = WorldAge(nowMillis) - Def.PreWaitTime; }

        public void Remove(RemovalReason r) { if (!Removed) { Phase = MotionPhase.Removed; Removal = r; } }

        // ------------------------------------------------------------------ tick
        /// <summary>Advance to <paramref name="nowMillis"/>. <paramref name="pos"/> = the character's pose before this tick's motion.</summary>
        public DisplacementStep Step(int nowMillis, Vector2 pos, IMovementMap map)
        {
            var r = new DisplacementStep { Position = pos };
            if (Removed) { r.Phase = MotionPhase.Removed; r.Remove = true; r.Reason = Removal; return r; }
            float worldAge = WorldAge(nowMillis);
            float age = worldAge - Def.PreWaitTime;
            bool inPre = Def.PreWaitTime > 0 ? worldAge <= Def.PreWaitTime + 0.0005f : worldAge <= 0;
            if (inPre)
            {
                StartPosition = pos; prevDesired = pos;   // P0 = pose on the last tick with age <= PreWaitTime
                Phase = Def.PreWaitTime > 0 ? MotionPhase.PreWait : MotionPhase.Moving;
                r.Phase = Phase; r.Flags = FlagsFor(Phase);
                return r;
            }
            if (!started)
            {
                started = true; prevDesired = StartPosition;
                if (!Def.CalculateTargetOnSpawn && Def.Kind == DisplacementKind.Travel && !Retargeted)
                {
                    Retarget(StartPosition, Cursor, AimAtRetarget != null ? AimAtRetarget(this) : null);
                    r.TargetChanged = true;
                }
            }
            // PostWait starts on the tick after a stop tick, or after the arrival tick (age >= totalDuration)
            float totalDuration = (Def.IsCurveTravel && !OneWayTrip) ? Duration * 2f : Duration;
            bool wasPost = stopApplied || (ArrivalTickIsMoving ? lastAge >= totalDuration : age >= totalDuration);
            if (holding && ForcedStop) stopApplied = true;
            bool keepToDuration = Def.DestroyAfterDuration || (Def.Rule != null && Def.Rule.HoldUntilDuration);
            float end = ForcedStop && !keepToDuration ? StoppedAge : totalDuration;
            bool removeNow = age >= end + (Def.Rule != null && Def.Rule.NoPostWait ? 0 : Def.PostWaitTime) - 1e-6f;
            bool stepOnRemoval = Def.Kind == DisplacementKind.Dash ? DashStepsOnRemovalTick : Def.Kind == DisplacementKind.Travel ? TravelStepsOnRemovalTick : KnockbackStepsOnRemovalTick;
            if (!holding && !(removeNow && !stepOnRemoval))
            {
                Vector2 desired;
                if (Def.IsCurveTravel && !OneWayTrip && age >= Duration)
                {
                    // Return leg (retail #f.#bt / #f.#lf Update: age >= Duration && !OneWayTrip -> TargetPosition to StartPosition over [Duration, 2*Duration])
                    float u = Duration > 0 ? Math.Max(0, Math.Min(1, (age - Duration) / Duration)) : 1;
                    float f = Def.Shape(u, LerpFactor);
                    desired = new Vector2(TargetPosition.X + (StartPosition.X - TargetPosition.X) * f, TargetPosition.Y + (StartPosition.Y - TargetPosition.Y) * f);
                }
                else
                {
                    float u = Duration > 0 ? Math.Max(0, Math.Min(1, age / Duration)) : 1;
                    float f = Def.Shape(u, LerpFactor);
                    desired = new Vector2(StartPosition.X + (TargetPosition.X - StartPosition.X) * f, StartPosition.Y + (TargetPosition.Y - StartPosition.Y) * f);
                }
                var step = new Vector2(desired.X - prevDesired.X, desired.Y - prevDesired.Y);
                prevDesired = desired;
                bool hit = false;
                int flags = FlagsFor(MotionPhase.Moving).CollisionFlags;
                float radius = Def.Kind == DisplacementKind.Dash && DashUsesObjectRadius ? Def.ObjectMapRadius : MoverRadius;
                var resp = Def.Kind == DisplacementKind.Dash ? DashWalls : Def.Kind == DisplacementKind.Travel ? TravelWalls : KnockbackWalls;
                r.Position = map != null ? map.Move(pos, new Vector2(pos.X + step.X, pos.Y + step.Y), radius, flags, resp, out hit) : new Vector2(pos.X + step.X, pos.Y + step.Y);
                r.WallHit = hit;
                if (ForcedStop) { holding = true; stopApplied = true; }
            }
            lastAge = age;
            if (removeNow)
            {
                Remove(RemovalReason.Expired);
                r.Remove = true; r.Reason = Removal; r.Phase = MotionPhase.Removed; r.Flags = FlagsFor(MotionPhase.Removed);
                return r;
            }
            Phase = wasPost ? MotionPhase.PostWait : MotionPhase.Moving;
            r.Phase = Phase; r.Flags = FlagsFor(Phase);
            return r;
        }

        /// <summary>
        /// Pure read-only preview of the character MotionFlags this displacement holds on tick <paramref name="nowMillis"/>
        /// without mutating phase, position, or removal state. Retail clears IsUnHitable when a TravelBuff/Dash finishes Moving
        /// (enters PostWait or expires) before projectiles sweep on that tick, whereas newly cast displacements spawn after
        /// projectiles sweep (10-replay corpus: 27/27 displacement IsUnHitable 1->0 retail hits — 13 expired + 14 entering
        /// PostWait — with 0/28 target movement on that tick and 0/93 0->1 hits from PreWait->Moving transitions; fixes 28 vs 1).
        /// </summary>
        public MotionFlags PeekFlags(int nowMillis)
        {
            if (Removed) return FlagsFor(MotionPhase.Removed);
            float worldAge = WorldAge(nowMillis);
            float age = worldAge - Def.PreWaitTime;
            bool inPre = Def.PreWaitTime > 0 ? worldAge <= Def.PreWaitTime + 0.0005f : worldAge <= 0;
            if (inPre) return FlagsFor(Def.PreWaitTime > 0 ? MotionPhase.PreWait : MotionPhase.Moving);
            // Delayed-retarget TravelBuff has not recomputed Duration until Step runs on its first moving tick.
            if (!started && !Def.CalculateTargetOnSpawn && Def.Kind == DisplacementKind.Travel && !Retargeted)
                return FlagsFor(MotionPhase.Moving);
            // same totals as Step: a curve-travel buff with OneWayTrip false (CelestialSplit/CelestialRift landing outside the map) travels 2*Duration
            float totalDuration = (Def.IsCurveTravel && !OneWayTrip) ? Duration * 2f : Duration;
            bool wasPost = stopApplied || (ArrivalTickIsMoving ? lastAge >= totalDuration : age >= totalDuration);
            bool keepToDuration = Def.DestroyAfterDuration || (Def.Rule != null && Def.Rule.HoldUntilDuration);
            float end = ForcedStop && !keepToDuration ? StoppedAge : totalDuration;
            bool removeNow = age >= end + (Def.Rule != null && Def.Rule.NoPostWait ? 0 : Def.PostWaitTime) - 1e-6f;
            if (removeNow) return FlagsFor(MotionPhase.Removed);
            return FlagsFor(wasPost ? MotionPhase.PostWait : MotionPhase.Moving);
        }

        /// <summary>Character states for a phase (verified per type in movement.md 4.2, 5.2, 6.2).</summary>
        public MotionFlags FlagsFor(MotionPhase p)
        {
            var f = new MotionFlags { Active = p != MotionPhase.Removed, CollisionFlags = CharacterFlags };
            if (p == MotionPhase.Removed) return f;
            var o = Def.OptionsFor(p);
            switch (Def.Kind)
            {
                case DisplacementKind.Dash:
                    f.IsTravelling = p != MotionPhase.PostWait; f.IsMovementControlled = true; f.IsMovementImpaired = true;
                    f.IsImmaterial = true;   // template behaviour: set even without the Immaterial option, through PostWait
                    break;
                case DisplacementKind.Travel:
                    f.IsTravelling = true; f.IsMovementImpaired = true;
                    f.IsImmaterial = (o & TravelOptions.Immaterial) != 0;
                    break;
                default:
                    f.IsTravelling = true; f.IsMovementControlled = true; f.IsMovementImpaired = true;
                    f.IsInterrupted = InterruptsTarget != null && InterruptsTarget(this);
                    return f;
            }
            f.IsUnHitable = (o & TravelOptions.Unhittable) != 0;
            f.IsInterrupted = (o & TravelOptions.Interrupted) != 0;
            f.IsRotationImpaired = (o & TravelOptions.LockRotations) != 0;
            f.IsHudInvisible = (o & TravelOptions.InvisibleHud) != 0;
            f.IsModelInvisible = (o & TravelOptions.InvisibleModel) != 0;
            f.IsInvulnerable = (o & TravelOptions.Invulnerable) != 0;
            if (Def.IsCurveTravel) f.CollisionFlags = 0;   // CelestialSplit/CelestialRift: CollisionFlags = None (548/548), crosses low walls (109/109)
            else if ((o & TravelOptions.IgnoreWalls) != 0) f.CollisionFlags = CollisionBits.IgnoreWallsFlags;
            return f;
        }

        /// <summary>
        /// First character the dash body touches on the segment a→b this tick (swept circle Def.Radius vs SpellCollisionRadius),
        /// skipping the dasher, unhittable/dead characters and (unless the rule says so) allies. Returns -1 when none.
        /// </summary>
        public int FindContact(Vector2 a, Vector2 b, IReadOnlyList<CharacterView> chars)
        {
            int best = -1; float bestT = float.MaxValue;
            var ab = new Vector2(b.X - a.X, b.Y - a.Y); float L2 = V2.Dot(ab, ab);
            bool allies = Def.Rule != null && Def.Rule.ContactAllies;
            for (int i = 0; i < chars.Count; i++)
            {
                var c = chars[i];
                if (c.Id == Target || c.IsDead || c.IsUnHitable) continue;
                if (!allies && c.Team == Team) continue;
                float R = Def.Radius + c.SpellCollisionRadius;
                float t = L2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(new Vector2(c.Position.X - a.X, c.Position.Y - a.Y), ab) / L2)) : 0;
                var q = new Vector2(a.X + ab.X * t, a.Y + ab.Y * t);
                if (V2.Dist(q, c.Position) <= R && t < bestT) { bestT = t; best = i; }
            }
            return best;
        }
    }

    /// <summary>Displacement slot of one character: the newest displacement replaces the older one on its spawn tick (empty payload).</summary>
    public sealed class CharacterDisplacements
    {
        public Displacement Active { get; private set; }
        /// <summary>Install <paramref name="d"/>; returns the displaced older object (already marked Replaced) or null.</summary>
        public Displacement Add(Displacement d)
        {
            var old = Active;
            if (old != null && !old.Removed) old.Remove(RemovalReason.Replaced); else old = null;
            Active = d;
            return old;
        }
        /// <summary>Clear the active displacement when a kit script removes its own displacement entity early (e.g. MoltenFist DashHit).</summary>
        public void Clear() { Active = null; }
        public DisplacementStep Step(int nowMillis, Vector2 pos, IMovementMap map)
        {
            if (Active == null) return new DisplacementStep { Position = pos, Phase = MotionPhase.Removed };
            var r = Active.Step(nowMillis, pos, map);
            if (r.Remove) Active = null;
            return r;
        }
    }
}
