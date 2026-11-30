// Data-driven projectile component (retail v410 rules, dataserver/specs/projectile.md).
// Motion mirrors the retail shared helper #f.#4b::UpdatePosition:
//   u = min((Age - ReflectTime) / (Range / Speed), 1)
//   Position = Lerp(Start, Start + Dir*Range, PositionCurve(u)) + Right(Dir) * SidePositionCurve(u)
// Collision uses retail CollisionLibrary (CircleCollisions sweep, SpatialMapCollision on the arena .clg).
using System;
using System.Collections.Generic;
using CollisionLibrary;
using MathCore;

namespace DataHost.Components
{
    public enum ProjectileTemplate { Projectile, Bouncing, AOE, Curve, Curve2 }

    /// <summary>Why a projectile left the world. Payload fields that apply are filled in <see cref="ProjectileRemoval"/>.</summary>
    public enum RemovalKind { None, Hit, RangeEnd, Pierce, Wall, LifeTimeEnd }

    public sealed class ProjectileRemoval
    {
        public RemovalKind Kind;
        public int Millis;
        /// <summary>Hit target (Hit) or last pierced target (Pierce).</summary>
        public EntityId Target;
        /// <summary>Flight age in seconds (payload key -845891075). Not sent for Wall.</summary>
        public float ElapsedSeconds;
        public int PierceCount;
        public Vector2 WallPoint, WallNormal;
        public int WallFlags, WallGeometryId;
        public override string ToString() { return Kind + "@" + Millis + (Kind == RemovalKind.Hit || Kind == RemovalKind.Pierce ? " " + Target : ""); }
    }

    /// <summary>Per-type constants, read once from the retail type (inherited, ConstantReference followed).</summary>
    public sealed class ProjectileDef
    {
        public const int ProjectileId = 25, BouncingId = 1176536188, AOEId = 1689949298, CurveId = 65219761, Curve2Id = 528911895;
        public readonly RetailType Type;
        public readonly ProjectileTemplate Template;
        public readonly float Speed, ConstRange;
        /// <summary>SpawnOffset (x = right, y = forward).</summary>
        public readonly Vector2 SpawnOffset;
        public readonly CurveSampler PositionCurve, SidePositionCurve;
        public readonly bool Piercing, DestroyAtEnd, DestroyOnMapCollision, IsReflectable, CanBeDestroyedBySpells, IsConsumable;
        /// <summary>Type carries the PriorityCollision component: allies are candidates at PriorityCollisionRadius (sorted after enemies).</summary>
        public readonly bool PriorityCollision;
        public readonly float PriorityCollisionRadius, OwnerCollisionRadius, BounceDelay, MaxLifeTime;
        public readonly bool IsDuplicate;
        public readonly int ProjectileCollisionFilter, DefaultCategoryFilter, SpellCollisionCategory, PriorityCollisionFilter, OwnerCollisionFilter;
        public readonly ProjectileRule Rule;

        /// <summary>Range the wire carries: constant Range minus the forward spawn offset.</summary>
        public float SyncedRange { get { return ConstRange - SpawnOffset.Y; } }

        ProjectileDef(RetailType t)
        {
            Type = t;
            Template = t.Is(BouncingId) ? ProjectileTemplate.Bouncing : t.Is(ProjectileId) ? ProjectileTemplate.Projectile
                : t.Is(AOEId) ? ProjectileTemplate.AOE : t.Is(Curve2Id) ? ProjectileTemplate.Curve2 : ProjectileTemplate.Curve;
            Speed = t.Single("Speed");
            ConstRange = t.Single("Range");
            var so = t.Vector2("SpawnOffset"); SpawnOffset = V2.Make(so.X, so.Y);
            PositionCurve = CurveSampler.For(t, "PositionCurve");
            SidePositionCurve = CurveSampler.For(t, "SidePositionCurve");
            Rule = ProjectileRules.Get(t.Id);
            Piercing = Rule != null && Rule.Piercing.HasValue ? Rule.Piercing.Value : t.Bool("PiercingProjectile");
            DestroyAtEnd = t.Bool("DestroyAtEnd", true);
            DestroyOnMapCollision = t.Bool("DestroyOnMapCollision", true) && t.Bool("BreaksOnMapCollision", true);
            IsReflectable = t.Bool("IsReflectable", true);
            CanBeDestroyedBySpells = t.Bool("CanBeDestroyedBySpells", true);
            IsConsumable = t.Bool("IsConsumable", true);
            PriorityCollision = t.Is("PriorityCollision");
            RetailState s;
            PriorityCollisionRadius = t.TryState("PriorityCollisionRadius", out s) ? (float)s.DefaultFloat : 0;
            OwnerCollisionRadius = t.TryState("OwnerCollisionRadius", out s) ? (float)s.DefaultFloat : 0;
            IsDuplicate = t.Bool("IsDuplicate");
            BounceDelay = t.Single("BounceDelay");
            MaxLifeTime = t.Single("MaxLifeTime");
            ProjectileCollisionFilter = t.Enum(Template == ProjectileTemplate.Curve || Template == ProjectileTemplate.Curve2 ? "CurveProjectileCollisionFilter" : "ProjectileCollisionFilter").Value;
            DefaultCategoryFilter = t.Enum("DefaultCategoryFilter").Value;
            SpellCollisionCategory = t.Enum("SpellCollisionCategory").Value;
            PriorityCollisionFilter = t.Enum("PriorityCollisionFilter").Value;
            OwnerCollisionFilter = t.Enum("OwnerCollisionFilter").Value;
        }

        static readonly Dictionary<int, ProjectileDef> cache = new Dictionary<int, ProjectileDef>();
        public static ProjectileDef For(RetailType t)
        {
            ProjectileDef d;
            if (!cache.TryGetValue(t.Id, out d)) cache[t.Id] = d = new ProjectileDef(t);
            return d;
        }
        public static bool IsProjectileFamily(RetailType t) { return t.Is(ProjectileId) || t.Is(AOEId) || t.Is(CurveId) || t.Is(Curve2Id); }
    }

    /// <summary>
    /// Per-object exception hook (registry keyed by type id). Default behaviour is the generic data-driven rule;
    /// a rule overrides only what the evidence says differs. <see cref="Modeled"/> false marks known gaps.
    /// </summary>
    public class ProjectileRule
    {
        public string Name, Note;
        public bool Modeled = true;
        /// <summary>Overrides the PiercingProjectile constant.</summary>
        public bool? Piercing;
        /// <summary>Synced Range override (constant Range - SpawnOffset.y does not hold).</summary>
        public float? SyncedRange;
        /// <summary>Candidate filter: return false to skip; may change the projectile-side contact radius.</summary>
        public virtual bool Candidate(Projectile p, CharacterView c, ref float projectileRadius) { return true; }
    }

    public static class ProjectileRules
    {
        static readonly Dictionary<int, ProjectileRule> byId = new Dictionary<int, ProjectileRule>();
        public static void Register(int typeId, ProjectileRule r) { byId[typeId] = r; }
        public static ProjectileRule Get(int typeId) { ProjectileRule r; return byId.TryGetValue(typeId, out r) ? r : null; }
        public static IEnumerable<KeyValuePair<int, ProjectileRule>> All { get { return byId; } }

        /// <summary>Documented v410 exceptions (spec section 10). Call once before the first ProjectileDef.For.</summary>
        public static void InstallDefaults(RetailCatalog cat)
        {
            Action<string, ProjectileRule> reg = (name, r) =>
            {
                foreach (var t in cat.FindAll(name)) if (ProjectileDef.IsProjectileFamily(t)) { r.Name = name; Register(t.Id, r); }
            };
            reg("IceLance", new ProjectileRule { Piercing = false, Note = "PiercingProjectile=True in data but consumed by the first champion hit (plain Target payload)." });
            foreach (var n in new[] { "SoulBolt", "SoulBoltPixie" })
                reg(n, new ProjectileRule { Note = "Ally hits at PriorityCollisionRadius come from the generic PriorityCollision handling; PriorityCollisionFilter/OwnerCollisionRadius not modeled." });
            foreach (var n in new[] { "GrandConjuration", "GrandConjurationDuplicate" })
                reg(n, new ProjectileRule { Piercing = true, Note = "Bespoke pierce payload; synced Range 11.5 (battlerite?) only from replay seed; wall reflection is generic (DestroyOnMapCollision=False)." });
            foreach (var n in new[] { "TrickShotLeft", "TrickShotRight", "DuplicateTrickShotLeft", "DuplicateTrickShotRight", "TrickShotSingleProjectile", "StackedDeckLeft", "StackedDeckRight", "StackedDeckProjectile" })
                reg(n, new ProjectileRule { Modeled = false, Note = "SidePositionCurve, PriorityCollision (enemy over ally) and OwnerCollisionFilter+IsDuplicate (clone cards hitting owner at OwnerCollisionRadius) are generic; duplicates still spawn from a clone origin." });
            foreach (var n in new[] { "EntanglingRootsProjectile", "SpiritGuide", "AegisOfValor" })
                reg(n, new ProjectileRule { Modeled = false, Note = "guideContact removal against a guide target (not a character) not modeled." });
            reg("PolarBarrierProjectileAlt", new ProjectileRule { Modeled = false, Note = "Living projectile (Health, StopAge, CanHitDuration); bespoke end." });
            reg("HealingPotion", new ProjectileRule { Modeled = false, Note = "AOE removal 0-2 ticks after LifeTime (splash delay unknown)." });
            reg("CannonShot", new ProjectileRule { Modeled = false, Note = "Owner is not a champion; most hits are on non-characters." });
            reg("MalevolentSpiritSecond", new ProjectileRule { Modeled = false, Note = "Bounce hold is generic (BounceDelay); bounce target selection not modeled." });
        }
    }

    /// <summary>
    /// One projectile instance. Host contract: call <see cref="Tick"/> once per world tick (including the spawn tick)
    /// before characters move; the world supplies the tick's clock and pre-move character poses.
    /// </summary>
    public sealed class Projectile
    {
        public readonly ProjectileDef Def;
        public readonly EntityId Id;
        public readonly StateBag State;
        /// <summary>World millis at spawn, and the epoch from which Age counts (differs after a bounce hold).</summary>
        public int SpawnMillis { get; private set; }
        public int EpochMillis { get; private set; }
        public ProjectileRemoval Removal { get; private set; }
        public bool Removed { get { return Removal != null; } }
        /// <summary>Characters hit so far by a piercing projectile, in order.</summary>
        public readonly List<EntityId> PierceHits = new List<EntityId>();
        public int Redirects { get; private set; }
        Vector2? pendingStart, pendingDir;

        /// <summary>
        /// Tick order. True: the projectile's own update (character contacts, then range end) resolves first and the map
        /// pass runs after it, so a wall only ends a flight on a tick with no character contact and no range end.
        /// False: wall and character contacts compete by distance along the swept segment.
        /// </summary>
        public static bool MapPassAfterUpdate = true;
        /// <summary>
        /// Experiment switch (default 0 = retail as measured): with MapPassAfterUpdate, a character contact on the tick the swept segment
        /// also meets a wall wins regardless of where along the segment it lies. 1 = the contact counts only if its parameter along the
        /// segment does not lie beyond the wall hit (+ WallContactSlack); 2 = only if the target centre is not behind the wall seen from
        /// the wall contact. v410 projectile gate (2026-11-29): 1 and 2 both lose SoulBolt 261124-053721 565:5 (retail Hit with the
        /// contact at t=0.85 past a wall at t=0.09, about 1.3 m beyond it; no slack up to 0.6 recovers it) and gain no flight; no v410 flight
        /// shows a wall removal on a tick with a character contact past the wall. So contacts resolve before the map pass, as before.
        /// </summary>
        public static int WallOccludesContacts = 0;
        /// <summary>Slack (segment fraction) allowed past the wall contact for mode 1.</summary>
        public static float WallContactSlack = 0f;
        /// <summary>Use the analytic sweep instead of retail CircleCollisions (diagnostics only).</summary>
        public static bool AnalyticSweep;
        /// <summary>Counts of retail-vs-analytic sweep disagreements (diagnostics).</summary>
        public static int SweepDisagreements, SweepTests;

        Projectile(ProjectileDef def, EntityId id, EntityId owner, int team, int nowMillis)
        {
            Def = def; Id = id;
            State = StateBag.FromDefaults(def.Type);
            State["Owner"] = owner; State["OriginalOwner"] = owner; State["Team"] = team;
            State["ServerCreateTime"] = nowMillis / 1000f;
            SpawnMillis = EpochMillis = nowMillis;
        }

        public EntityId Owner { get { return State.Id("Owner"); } }
        public int Team { get { return State.Int("Team"); } }
        public Vector2 StartPosition { get { return State.Vec("StartPosition"); } }
        public Vector2 Direction { get { return State.Vec("Direction"); } }
        public float Range { get { return State.Float("Range"); } }
        public Vector2 Position { get { return State.Vec("Position"); } }
        public float Duration { get { return Def.Speed > 0 ? Range / Def.Speed : 0; } }

        /// <summary>Data-driven spawn: StartPosition = owner + Dir*SpawnOffset.y + Right(Dir)*SpawnOffset.x; Range = constant - SpawnOffset.y.</summary>
        public static Projectile Spawn(ProjectileDef def, EntityId id, EntityId owner, int team, Vector2 ownerPos, Vector2 aimDir, int nowMillis)
        {
            var d = V2.Norm(aimDir);
            var start = ownerPos + d * def.SpawnOffset.Y + V2.Right(d) * def.SpawnOffset.X;
            float range = def.Rule != null && def.Rule.SyncedRange.HasValue ? def.Rule.SyncedRange.Value : def.SyncedRange;
            return FromSynced(def, id, owner, team, start, d, range, nowMillis);
        }

        /// <summary>Spawn from synced values (replay seed or a cast system that computed them). Direction is normalized.</summary>
        public static Projectile FromSynced(ProjectileDef def, EntityId id, EntityId owner, int team, Vector2 start, Vector2 dir, float range, int nowMillis)
        {
            var p = new Projectile(def, id, owner, team, nowMillis);
            var d = V2.Norm(dir);
            p.State["StartPosition"] = start; p.State["Direction"] = d; p.State["Range"] = range;
            p.State["Position"] = start; p.State["LastPosition"] = start;
            p.State["Duration"] = 0f; p.State["Age"] = 0f; p.State["ReflectTime"] = 0f;
            if (def.Template == ProjectileTemplate.Bouncing && def.BounceDelay > 0) { /* caller decides via BeginBounceHold */ }
            if (def.Template == ProjectileTemplate.Curve || def.Template == ProjectileTemplate.Curve2) p.State["LifeTime"] = def.MaxLifeTime;
            return p;
        }

        /// <summary>AOEProjectile: flies Start->Target, LifeTime = |Target-Start| / Speed (wire field LifeTime).</summary>
        public static Projectile SpawnAOE(ProjectileDef def, EntityId id, EntityId owner, int team, Vector2 start, Vector2 target, int nowMillis)
        {
            var p = new Projectile(def, id, owner, team, nowMillis);
            p.State["StartPosition"] = start; p.State["TargetPosition"] = target; p.State["Position"] = start;
            p.State["LifeTime"] = def.Speed > 0 ? V2.Dist(start, target) / def.Speed : 0f;
            return p;
        }

        /// <summary>BouncingProjectile bounce object: hold for BounceDelay with Age at 0 (IsDelayingBounce), then fly from start/dir.</summary>
        public void BeginBounceHold(Vector2? start = null, Vector2? dir = null)
        {
            State["IsDelayingBounce"] = true; pendingStart = start; pendingDir = dir;
        }
        /// <summary>Supply (or replace) the bounce leg's start and direction before the hold ends.</summary>
        public void SetBounceLeg(Vector2 start, Vector2 dir) { pendingStart = start; pendingDir = dir; }

        /// <summary>Redirect (reflect): new start/direction; flight age restarts (ReflectTime = Age now). Optional owner/team change.</summary>
        public void Redirect(Vector2 start, Vector2 dir, float? reflectTime = null, EntityId? newOwner = null, int? newTeam = null)
        {
            State["StartPosition"] = start; State["Direction"] = V2.Norm(dir);
            State["ReflectTime"] = reflectTime ?? State.Float("Age");
            State["Position"] = start;
            State["IsReflected"] = true;
            if (newOwner.HasValue) State["Owner"] = newOwner.Value;
            if (newTeam.HasValue) State["Team"] = newTeam.Value;
            Redirects++;
        }

        /// <summary>Retail UpdatePosition for a given flight age (Age - ReflectTime).</summary>
        public Vector2 PositionAt(float flightAge)
        {
            var start = StartPosition; var dir = Direction; float range = Range, dur = Duration;
            float u = dur > 0 ? flightAge / dur : 1;
            if (u > 1) u = 1;
            float c = Def.PositionCurve != null ? Def.PositionCurve.Sample(u) : Math.Max(0, u);
            var pos = Vector2.Lerp(start, start + dir * range, c);
            if (Def.SidePositionCurve != null) pos = pos + V2.Right(dir) * Def.SidePositionCurve.Sample(u);
            return pos;
        }

        ProjectileRemoval Remove(RemovalKind k, int now, float elapsed)
        {
            Removal = new ProjectileRemoval { Kind = k, Millis = now, ElapsedSeconds = elapsed };
            return Removal;
        }

        /// <summary>Advance to the world's current tick. Returns the removal when the projectile ends this tick, else null.</summary>
        public ProjectileRemoval Tick(IWorldQuery w)
        {
            if (Removed) return Removal;
            int now = w.NowMillis;
            if (State.Bool("IsDelayingBounce"))
            {
                if ((now - SpawnMillis) / 1000f + 1e-4f < Def.BounceDelay) return null;
                // Hold over: this tick is the bounce leg's age-0 tick.
                State["IsDelayingBounce"] = false;
                EpochMillis = now;
                if (pendingStart.HasValue) { State["StartPosition"] = pendingStart.Value; State["Position"] = pendingStart.Value; State["LastPosition"] = pendingStart.Value; }
                if (pendingDir.HasValue) State["Direction"] = V2.Norm(pendingDir.Value);
                return null;
            }
            if (now <= EpochMillis) return null; // spawn tick: age 0, no motion, no collision test
            float age = (now - EpochMillis) / 1000f;
            State["Age"] = age;

            if (Def.Template == ProjectileTemplate.AOE)
            {
                float life = State.Float("LifeTime");
                State["Position"] = Vector2.Lerp(StartPosition, State.Vec("TargetPosition"), life > 0 ? Math.Min(age / life, 1f) : 1f);
                return age >= life ? Remove(RemovalKind.LifeTimeEnd, now, age) : null;
            }
            if (Def.Template == ProjectileTemplate.Curve || Def.Template == ProjectileTemplate.Curve2)
            {
                // Curve motion is unknown in v410 evidence; only the lifetime bound is modeled.
                float life = State.Float("LifeTime");
                return life > 0 && age >= life ? Remove(RemovalKind.LifeTimeEnd, now, age) : null;
            }

            float flight = age - State.Float("ReflectTime");
            var a = State.Vec("Position");
            var b = PositionAt(flight);
            State["LastPosition"] = a; State["Position"] = b; State["Duration"] = flight;

            // Map: retail swept circle against geometry matching CollisionFlags, radius MapCollisionRadius.
            float tWall = float.PositiveInfinity; MapHit wall = default(MapHit);
            float mapR = State.Float("MapCollisionRadius");
            if (w.SweepMap(a, b, mapR, State.Int("CollisionFlags", 71), out wall))
                tWall = SegParam(a, b, wall.Point + wall.Normal * mapR);

            // Characters: swept segment vs pre-move poses, contact = Radius + SpellCollisionRadius.
            // PriorityCollision types (TrickShot*, SoulBolt*, MothProjectile*, Bloodsucker) declare two filters:
            // ProjectileCollisionFilter (enemies, Radius) and PriorityCollisionFilter (allies, PriorityCollisionRadius).
            // Retail runs the base Projectile pass (enemies, then RangeEnd) before the PriorityCollision / OwnerCollision
            // pass (allies and duplicate-card owner hits):
            //  - same-tick enemy-vs-ally overlaps: enemy wins 25/30 when nearest and enemy-first disagree (50/55 overall);
            //  - RangeEnd tick (flight >= Duration, DestroyAtEnd): across all 99 v410+v409 replays, enemies hit 61 times
            //    while PriorityCollision allies hit 0/36 and duplicate-card owners hit 0/2 (non-PriorityCollision ally
            //    projectiles hit 22 times at RangeEnd).
            // OwnerCollisionFilter + IsDuplicate (clone-fired TrickShot copies: DuplicateTrickShot*, TrickShotSingleProjectile,
            // StackedDeckLeft/Right, ThreeOfAKindProjectile): Owner on the wire is the champion, FiredFrom is the clone;
            // the card skips FiredFrom and can hit Owner at OwnerCollisionRadius (0.35 m; v410+v409: 104/106 owner hits vs 0/106).
            List<KeyValuePair<float, CharacterView>> contacts = null;
            List<KeyValuePair<float, CharacterView>> secondary = null;
            float baseR = State.Float("Radius");
            var owner = Owner; int team = Team;
            var firedFrom = State.Id("FiredFrom");
            bool allowOwnerHit = Def.OwnerCollisionFilter != 0 && Def.IsDuplicate && !State.Bool("IsReflected");
            var chars = w.Characters;
            for (int i = 0; i < chars.Count; i++)
            {
                var c = chars[i];
                if (c.IsDead || c.IsUnHitable) continue;
                if (c.Id == owner && !allowOwnerHit) continue;
                if (!firedFrom.IsNone && c.Id == firedFrom) continue; // never hit the bounce source or emitting clone
                float r = baseR;
                bool isSecondary = false;
                if (c.Id == owner)
                {
                    r = Def.OwnerCollisionRadius > 0 ? Def.OwnerCollisionRadius : (Def.PriorityCollisionRadius > 0 ? Def.PriorityCollisionRadius : baseR);
                    isSecondary = true;
                }
                else if (c.Team == team)
                {
                    if (!Def.PriorityCollision) continue;
                    if (Def.PriorityCollisionRadius > 0) r = Def.PriorityCollisionRadius;
                    isSecondary = true;
                }
                if (Def.Rule != null && !Def.Rule.Candidate(this, c, ref r)) continue;
                if (Def.Piercing && PierceHits.Contains(c.Id)) continue;
                float t;
                if (!Sweep(a, b, r, c.Position, c.SpellCollisionRadius, out t) || (!MapPassAfterUpdate && t > tWall)) continue;
                if (MapPassAfterUpdate && !float.IsPositiveInfinity(tWall) && Occluded(w, a, b, t, tWall, mapR, c)) continue;
                if (isSecondary)
                {
                    if (secondary == null) secondary = new List<KeyValuePair<float, CharacterView>>();
                    secondary.Add(new KeyValuePair<float, CharacterView>(t, c));
                }
                else
                {
                    if (contacts == null) contacts = new List<KeyValuePair<float, CharacterView>>();
                    contacts.Add(new KeyValuePair<float, CharacterView>(t, c));
                }
            }
            if (contacts != null)
            {
                contacts.Sort((x, y) => x.Key.CompareTo(y.Key));
                if (!Def.Piercing)
                {
                    State["CharacterTargetHit"] = contacts[0].Value.Id;
                    var rm = Remove(RemovalKind.Hit, now, flight); rm.Target = contacts[0].Value.Id; return rm;
                }
                foreach (var kv in contacts) PierceHits.Add(kv.Value.Id);
            }
            if (MapPassAfterUpdate && flight >= Duration && Def.DestroyAtEnd) return RangeEnd(now, flight);
            if (secondary != null)
            {
                secondary.Sort((x, y) => x.Key.CompareTo(y.Key));
                if (!Def.Piercing)
                {
                    State["CharacterTargetHit"] = secondary[0].Value.Id;
                    var rm = Remove(RemovalKind.Hit, now, flight); rm.Target = secondary[0].Value.Id; return rm;
                }
                foreach (var kv in secondary) PierceHits.Add(kv.Value.Id);
            }
            if (!float.IsPositiveInfinity(tWall))
            {
                if (Def.DestroyOnMapCollision)
                {
                    var rm = Remove(RemovalKind.Wall, now, flight); rm.WallPoint = wall.Point; rm.WallNormal = wall.Normal; rm.WallFlags = wall.Flags; rm.WallGeometryId = wall.GeometryId; return rm;
                }
                // DestroyOnMapCollision=False: reflect off the wall, flight restarts from the contact point.
                var n = V2.Norm(wall.Normal); var d = Direction;
                var refl = d - n * (2 * V2.Dot(d, n));
                Redirect(wall.Point + n * mapR, refl, age);
                return null;
            }
            if (flight >= Duration && Def.DestroyAtEnd) return RangeEnd(now, flight);
            return null;
        }

        bool Occluded(IWorldQuery w, Vector2 a, Vector2 b, float t, float tWall, float mapR, CharacterView c)
        {
            switch (WallOccludesContacts)
            {
                case 1: return t > tWall + WallContactSlack;
                case 2:
                    {   // the target's centre lies behind the wall seen from the contact point
                        if (t <= tWall) return false;
                        MapHit h; var p = a + (b - a) * tWall;
                        return w.SweepMap(p, c.Position, 0f, State.Int("CollisionFlags", 71), out h);
                    }
                default: return false;
            }
        }

        ProjectileRemoval RangeEnd(int now, float flight)
        {
            if (Def.Piercing && PierceHits.Count > 0)
            {
                var rm = Remove(RemovalKind.Pierce, now, flight); rm.Target = PierceHits[PierceHits.Count - 1]; rm.PierceCount = PierceHits.Count; return rm;
            }
            return Remove(RemovalKind.RangeEnd, now, flight);
        }

        static float SegParam(Vector2 a, Vector2 b, Vector2 p)
        {
            var ab = b - a; float L = V2.Dot(ab, ab);
            if (L <= 0) return 0;
            float t = V2.Dot(p - a, ab) / L;
            return t < 0 ? 0 : t > 1 ? 1 : t;
        }

        /// <summary>First contact parameter of a circle (radius rA) moving a->b with a static circle; retail CircleCollisions decides.</summary>
        static bool Sweep(Vector2 a, Vector2 b, float rA, Vector2 p, float rB, out float t)
        {
            bool analytic = FirstContact(a, b, p, rA + rB, out t);
            if (AnalyticSweep) return analytic;
            Vector2 point, normal, resolved;
            bool retail = CircleCollisions.CheckMovingCircleToStaticCircleCollision(a, b, rA, p, rB, false, false, out point, out normal, out resolved);
            SweepTests++;
            if (retail != analytic)
            {
                SweepDisagreements++;
                // Starting overlap: the analytic test reports t=0; trust it (retail sweeps may ignore initial overlap).
                if (analytic && t == 0) return true;
            }
            if (retail && !analytic) t = SegParam(a, b, resolved);
            return retail;
        }

        static bool FirstContact(Vector2 a, Vector2 b, Vector2 p, float R, out float t)
        {
            t = 0;
            var ab = b - a; var ap = a - p;
            float A = V2.Dot(ab, ab), B = 2 * V2.Dot(ab, ap), C = V2.Dot(ap, ap) - R * R;
            if (C <= 0) return true;
            if (A == 0) return false;
            float disc = B * B - 4 * A * C;
            if (disc < 0) return false;
            t = (float)((-B - Math.Sqrt(disc)) / (2 * A));
            return t >= 0 && t <= 1;
        }
    }
}
