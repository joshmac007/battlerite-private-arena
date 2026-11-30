// Data rule: does a hit by a retail object knock the target back, and where to.
// Evidence: every Knockback-family object in the five v410 recordings joined to its source object
// (outputs/Data host - movement gate.json "knockbackRules"; specs/movement.md section 6.1).
//
//   spec = KnockbackRules.For(source)            // null = this source never knocks back
//   KnockbackRules.Plan(spec, hit, out tp, out dur, out dir);   // or KnockbackRules.Create(spec, hit, nowMs)
//
// Rule (verified on the v410 spawns, residuals in the gate report):
//   * Carrier: the source itself when it declares a usable KnockbackType (KnockbackRange > 0 or a distance-scaled
//     duration, UseKnockback not False, not IsGrip); otherwise the buff it applies on hit (DebuffType/BuffType/...)
//     when that buff declares one (SeismicShock -> SeismicShockDebuff, RootClawThird -> RootClawControlBuff).
//     Spawned object = carrier.KnockbackType, Duration = carrier.KnockbackDuration, distance = carrier.KnockbackRange.
//   * Direction by the source's template: Projectile -> its travel Direction; Melee / Dash / Channeling buff ->
//     the owner's AimDirection; TravelBuff landing, PBAoE and aura buffs -> owner -> target; Throw / AreaObject ->
//     impact centre -> target; pulls (KnockbackDurationPerRange, KnockbackDurationPerDistance) -> target -> owner,
//     stopping PullStopDistance short of the owner, Duration = (KnockbackBaseDuration +) perRange * distance.
//   * Input influence (the +-0.3 m "spread"): TargetPosition += unit(target InputDirection) * k with
//         k = Influence * MovementSpeed * Duration * g,  g = KnockbackCanCastAbilities ? 1 - exp(-(Range/Duration)/InfluenceSpeed) : 1
//     Influence = KnockbackInfluence (default 1). The offset is exactly along the input (perpendicular residual < 1 cm);
//     g is an empirical fit (inferred), MovementSpeed is the target's synced MovementSpeed on the spawn tick.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using MathCore;

namespace DataHost.Movement
{
    public enum PushFrom { TravelDirection, OwnerAim, OwnerToTarget, CenterToTarget, PullToOwner }

    /// <summary>Everything a knockback needs from its source (resolved once per source type).</summary>
    public sealed class KnockbackSpec
    {
        public RetailType Source, Carrier, Type;
        public DisplacementDef Def;
        public PushFrom From;
        public float Range, Duration, MinRange, MaxRange, DurationPerRange, BaseDuration, Influence = 1f, MoveFactor = -1f;
        public bool Pull, CanCastAbilities = true, Modeled = true, VariableRange;
        /// <summary>Variants only: the condition under which this spec replaces the base one ("ownerBuff:SpringBuff",
        /// "targetBuff:Static", "self", "script:Hunger"), and the buff type it names when there is one.</summary>
        public string Condition; public RetailType ConditionType;
        /// <summary>How the carrier was found ("self" or "Source.ConstName").</summary>
        public string Via = "self", Note;

        /// <summary>Pull: distance = max(0, |owner - target| - PullStopDistance). Push: Range.</summary>
        public float DistanceFor(float ownerDistance)
        {
            if (!Pull) return Range;
            return Math.Max(0f, ownerDistance - KnockbackRules.PullStopDistance);
        }

        /// <summary>Duration = KnockbackDuration, or BaseDuration + DurationPerRange * distance for distance-scaled pulls.</summary>
        public float DurationFor(float distance)
        {
            if (DurationPerRange > 0) return BaseDuration + DurationPerRange * distance;
            return Duration;
        }

        /// <summary>Length of the input offset added to TargetPosition (metres along the target's InputDirection).</summary>
        public float InputOffset(float movementSpeed, float distance, float duration)
        {
            if (duration <= 0 || movementSpeed <= 0 || Influence <= 0) return 0f;
            double g = CanCastAbilities ? 1 - Math.Exp(-(distance / duration) / KnockbackRules.InfluenceSpeed) : 1.0;
            return (float)(Influence * movementSpeed * duration * g);
        }

        public override string ToString()
        {
            return (Source != null ? Source.Name : "?") + " -> " + (Type != null ? Type.Name : "?") + " via " + Via + " from " + From +
                   " R=" + Range + " D=" + Duration + (DurationPerRange > 0 ? " perRange=" + DurationPerRange + " base=" + BaseDuration : "") +
                   (Influence != 1f ? " infl=" + Influence : "") + (CanCastAbilities ? "" : " noCast") + (Modeled ? "" : " (bespoke)");
        }
    }

    /// <summary>Per-hit inputs. Poses are the spawn-tick (hit tick) values.</summary>
    public struct KnockbackHit
    {
        public Vector2 TargetPos, OwnerPos, OwnerAim, InputDirection;
        /// <summary>Projectile travel direction (synced Direction); for melee its synced Direction, for a dash its heading.</summary>
        public Vector2? SourceDirection;
        /// <summary>Impact centre of a Throw / AreaObject (its TargetPosition or Position).</summary>
        public Vector2? SourceCenter;
        /// <summary>Target's MovementSpeed on the hit tick (0 disables the input offset).</summary>
        public float MovementSpeed;
    }

    public static class KnockbackRules
    {
        /// <summary>Speed scale of the input-influence factor g = 1 - exp(-(Range/Duration)/InfluenceSpeed) (gate fit: 6 m/s).</summary>
        public static float InfluenceSpeed = 6f;
        /// <summary>Pulls stop this far from the owner's centre (EvilClutch p50 1.27, RootClaw p50 1.20 m).</summary>
        public static float PullStopDistance = 1.25f;
        /// <summary>Add the input offset (false reproduces the plain P0 + dir * Range rule).</summary>
        public static bool UseInputInfluence = true;
        /// <summary>[verified, specs/oracle-findings.md s7, ProbeFormulas s3] retail #f.#dc::#ac: offset = InputDirection *
        /// (MovementSpeed*Duration*0.4 + distance*0.15) * KnockbackMoveFactor, length capped at 0.5*distance, only where
        /// KnockbackMoveFactor &gt; 0 (SeismicShock/TectonicShock debuffs 0.1; the Knockback template has AllowMovementInfluence False).
        /// Default false: the v410 synced TargetPositions contradict it as the only influence path. Movement gate 2026-11-29 with it on:
        /// knockbackRules TargetPosition within 0.05 m FireStormProjectile 55 -&gt; 8, WhiplashAlternate 30 -&gt; 1, StormMace 16 -&gt; 1,
        /// MoltenFist 16 -&gt; 5, ClarityPotion 6 -&gt; 0; input-held error p50 0.017 -&gt; 0.300 m. The pushes with KnockbackMoveFactor 0 do
        /// move their TargetPosition along the input, so another retail path (not #ac) applies it; keep the empirical
        /// Influence*MovementSpeed*Duration*g fit until that path is found.</summary>
        public static bool RetailInputInfluence = false;

        /// <summary>Sources whose inherited knockback constants are never used (bespoke residue).</summary>
        static readonly Dictionary<string, string> NoKnockback = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "MalevolentSpiritSecond", "bounce flight of MalevolentSpirit: inherits KnockbackType/Range but 0 of 14 enemy hits knocked back" },
        };
        /// <summary>Sources whose distance does not follow the data (spawn the knockback, but the target is approximate).</summary>
        static readonly Dictionary<string, string> Bespoke = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "ElectricShield", "BuffLinkEffect pull: distance ~0.7 x |owner - target| (min ~0.3 m left), Duration ~0.1 s per metre; not KnockbackRange 6 / 0.7 s" },
            { "PolarBarrierProjectileAlt", "KnockbackMinRange 0.6 / KnockbackMaxRange 3.5: observed 0.93-2.47 m, scaling source unknown" },
            { "PolarBarrierProjectile", "KnockbackMinRange / KnockbackMaxRange (scaling unknown)" },
            { "SpiritGuide", "observed distance 3.6 m (zero input) vs KnockbackRange 2.25 (x1.6, cause unknown); KnockbackInfluence 0.25 matches the input offset" },
            { "SeismicShockDebuff", "KnockbackMoveFactor 0.1; input offset 0.27 m, smaller than the default influence predicts" },
        };
        static readonly string[] AppliedBuffConsts = { "DebuffType", "BuffType", "StunType", "ControlBuffType", "BuffTypeEX" };

        static readonly Dictionary<int, KnockbackSpec> cache = new Dictionary<int, KnockbackSpec>();
        static readonly KnockbackSpec None = new KnockbackSpec();

        /// <summary>Knockback produced when <paramref name="source"/> hits an enemy, or null. <paramref name="get"/> optionally
        /// resolves effective (rite-modified) constants of a type: return null to fall back to the base constant.</summary>
        public static KnockbackSpec For(RetailType source, Func<RetailType, string, double?> get = null)
        {
            if (source == null) return null;
            if (get == null) { KnockbackSpec c; if (cache.TryGetValue(source.Id, out c)) return c == None ? null : c; }
            var s = Resolve(source, get);
            if (get == null) cache[source.Id] = s ?? None;
            return s;
        }

        static double F(RetailType t, string name, Func<RetailType, string, double?> get, double def = 0)
        {
            if (get != null) { var v = get(t, name); if (v.HasValue) return v.Value; }
            return t.Float(name, def);
        }

        /// <summary>Does this type itself declare a usable knockback?</summary>
        public static bool Declares(RetailType t, Func<RetailType, string, double?> get = null)
        {
            if (!t.HasConst("KnockbackType") || t.TypeRef("KnockbackType") == null) return false;
            if (t.HasConst("UseKnockback") && !t.Bool("UseKnockback")) return false;
            bool scaled = F(t, "KnockbackDurationPerRange", get) > 0 || F(t, "KnockbackDurationPerDistance", get) > 0;
            float range = (float)Math.Max(F(t, "KnockbackRange", get), Math.Max(F(t, "KnockbackMaxRange", get), F(t, "MaxKnockbackRange", get)));
            float dur = (float)F(t, "KnockbackDuration", get);
            return scaled || (range > 0 && dur > 0);
        }

        static KnockbackSpec Resolve(RetailType source, Func<RetailType, string, double?> get)
        {
            if (NoKnockback.ContainsKey(source.Name)) return null;
            if (source.HasConst("UseKnockback") && !source.Bool("UseKnockback")) return null;      // RootClaw / RootClawSecond: grip without the pull
            RetailType carrier = null; string via = "self";
            if (Declares(source, get) && !source.Bool("IsGrip")) carrier = source;
            else
            {
                foreach (var cn in AppliedBuffConsts)
                {
                    if (!source.HasConst(cn)) continue;
                    var b = source.TypeRef(cn);
                    if (b != null && Declares(b, get)) { carrier = b; via = source.Name + "." + cn; break; }
                }
            }
            if (carrier == null) return null;
            return Build(source, carrier, via, "", "", get);
        }

        /// <summary>Spec from the constants P+"KnockbackType"+S, P+"KnockbackRange"+S, ... of <paramref name="carrier"/>.</summary>
        static KnockbackSpec Build(RetailType source, RetailType carrier, string via, string pre, string suf, Func<RetailType, string, double?> get)
        {
            Func<string, string> N = n => pre + n + suf;
            var s = new KnockbackSpec { Source = source, Carrier = carrier, Via = via, Type = carrier.TypeRef(N("KnockbackType")) };
            if (s.Type == null) return null;
            s.Def = DisplacementDef.For(s.Type);
            s.Range = (float)F(carrier, N("KnockbackRange"), get);
            s.MinRange = (float)Math.Max(F(carrier, "KnockbackMinRange", get), F(carrier, "MinKnockbackRange", get));
            s.MaxRange = (float)Math.Max(F(carrier, "KnockbackMaxRange", get), F(carrier, "MaxKnockbackRange", get));
            if (s.Range <= 0 && s.MaxRange > 0) { s.Range = s.MaxRange; s.VariableRange = true; }
            s.Duration = (float)F(carrier, N("KnockbackDuration"), get);
            s.DurationPerRange = (float)Math.Max(F(carrier, "KnockbackDurationPerRange", get), F(carrier, "KnockbackDurationPerDistance", get));
            s.BaseDuration = (float)F(carrier, "KnockbackBaseDuration", get);
            s.Influence = (float)F(carrier, "KnockbackInfluence", get, 1);
            if (carrier.HasConst("KnockbackMoveFactor")) s.MoveFactor = (float)F(carrier, "KnockbackMoveFactor", get);
            s.CanCastAbilities = carrier.Bool(N("KnockbackCanCastAbilities"), carrier.Bool("KnockbackCanCastAbilities", true));
            s.Pull = s.DurationPerRange > 0 || carrier.Is("BuffLinkEffect");
            s.From = s.Pull ? PushFrom.PullToOwner : DirectionSource(source);
            string note;
            if (Bespoke.TryGetValue(carrier.Name, out note) || Bespoke.TryGetValue(source.Name, out note)) { s.Modeled = false; s.Note = note; }
            return s;
        }

        static readonly Dictionary<int, List<KnockbackSpec>> variantCache = new Dictionary<int, List<KnockbackSpec>>();

        /// <summary>Conditional knockbacks of a source (data, no per-object code):
        /// (a) owner buffs named by a GameObjectTypeId constant of the source that declare a knockback (BashCombo.SpringBuff,
        ///     BashCombo.ShockVaultBuff): the hit uses that buff's KnockbackType/Range/Duration while the owner carries it;
        /// (b) prefixed/suffixed constant sets P+"KnockbackType"+S (StormMace KnockbackTypeStatic -> StormMaceKnockback with
        ///     KnockbackRangeStatic/DurationStatic): condition "targetBuff:&lt;P+S&gt;" when a buff of that name exists, "self"
        ///     for ...Self (the knockback goes on the owner), else "script:&lt;P+S&gt;".</summary>
        public static List<KnockbackSpec> Variants(RetailType source)
        {
            List<KnockbackSpec> l; if (variantCache.TryGetValue(source.Id, out l)) return l;
            l = new List<KnockbackSpec>();
            var from = DirectionSource(source);
            foreach (var c in source.Consts.Values)
            {
                if (c.ValueType != "GameObjectTypeId" || c.Name.StartsWith("Upgrade", StringComparison.Ordinal) || c.Name == "AbilityType" || c.Name.StartsWith("Parent", StringComparison.Ordinal)) continue;
                int i = c.Name.IndexOf("KnockbackType", StringComparison.Ordinal);
                if (i >= 0)
                {
                    string pre = c.Name.Substring(0, i), suf = c.Name.Substring(i + "KnockbackType".Length);
                    if (pre.Length == 0 && suf.Length == 0) continue;
                    var v = Build(source, source, source.Name + "." + c.Name, pre, suf, null);
                    if (v == null || (v.Range <= 0 && v.DurationPerRange <= 0)) continue;
                    string cond = pre + suf; RetailType ct = source.Catalog.Types.FirstOrDefault(t => t.Name == cond && t.Is("Buff"));
                    v.Condition = cond == "Self" ? "self" : ct != null ? "targetBuff:" + cond : "script:" + cond; v.ConditionType = ct;
                    if (!v.Pull) v.From = from;
                    l.Add(v);
                    continue;
                }
                if (Array.IndexOf(AppliedBuffConsts, c.Name) >= 0) continue;
                var b = source.TypeRef(c.Name);
                if (b == null || b.Id == source.Id || !b.Is("Buff") || b.Is(DisplacementDef.KnockbackId) || !Declares(b)) continue;
                var ob = Build(source, b, source.Name + "." + c.Name, "", "", null);
                if (ob == null) continue;
                ob.Condition = "ownerBuff:" + b.Name; ob.ConditionType = b;
                if (!ob.Pull) ob.From = from;                       // the hit's own direction (melee -> owner aim)
                l.Add(ob);
            }
            variantCache[source.Id] = l;
            return l;
        }

        /// <summary>The knockback of one hit: the first variant whose condition holds (owner carries the buff / target carries
        /// the buff), else the base spec. Null = no knockback.</summary>
        public static KnockbackSpec ForHit(RetailType source, Func<RetailType, bool> ownerHasBuff, Func<RetailType, bool> targetHasBuff, Func<RetailType, string, double?> get = null)
        {
            if (source == null) return null;
            foreach (var v in Variants(source))
            {
                if (v.ConditionType == null) continue;
                if (v.Condition.StartsWith("ownerBuff:", StringComparison.Ordinal) && ownerHasBuff != null && ownerHasBuff(v.ConditionType)) return v;
                if (v.Condition.StartsWith("targetBuff:", StringComparison.Ordinal) && targetHasBuff != null && targetHasBuff(v.ConditionType)) return v;
            }
            return For(source, get);
        }

        /// <summary>Push direction by the hitting object's template.</summary>
        public static PushFrom DirectionSource(RetailType t)
        {
            if (t.Is("Projectile")) return PushFrom.TravelDirection;
            if (t.Is(DisplacementDef.TravelBuffId)) return PushFrom.OwnerToTarget;          // leap landing (ThunderClap, LightningStrikeLeap)
            if (t.Is(DisplacementDef.DashId) || t.Is("Melee") || t.Is("Channeling") || t.Is("Beam")) return PushFrom.OwnerAim;
            if (t.Is("Throw") || t.Is("AreaObject")) return PushFrom.CenterToTarget;
            return PushFrom.OwnerToTarget;                                                   // PBAoE, aura buffs (Whiplash, Smite)
        }

        public static Vector2 Direction(KnockbackSpec s, KnockbackHit h)
        {
            Vector2 v;
            switch (s.From)
            {
                case PushFrom.TravelDirection: v = h.SourceDirection ?? h.OwnerAim; break;
                case PushFrom.OwnerAim: v = h.SourceDirection ?? h.OwnerAim; break;      // melee Direction / dash heading when known
                case PushFrom.CenterToTarget: { var c = h.SourceCenter ?? h.OwnerPos; v = new Vector2(h.TargetPos.X - c.X, h.TargetPos.Y - c.Y); break; }
                case PushFrom.PullToOwner: v = new Vector2(h.OwnerPos.X - h.TargetPos.X, h.OwnerPos.Y - h.TargetPos.Y); break;
                default: v = new Vector2(h.TargetPos.X - h.OwnerPos.X, h.TargetPos.Y - h.OwnerPos.Y); break;
            }
            if (V2.Len(v) < 1e-4f) v = h.SourceDirection ?? h.OwnerAim;
            return V2.Norm(v);
        }

        /// <summary>TargetPosition / Duration / push direction of the knockback this hit creates.</summary>
        public static void Plan(KnockbackSpec s, KnockbackHit h, out Vector2 targetPosition, out float duration, out Vector2 dir)
        {
            dir = Direction(s, h);
            float D = s.DistanceFor(V2.Dist(h.OwnerPos, h.TargetPos));
            duration = s.DurationFor(D);
            targetPosition = new Vector2(h.TargetPos.X + dir.X * D, h.TargetPos.Y + dir.Y * D);
            if (UseInputInfluence && !s.Pull && V2.Len(h.InputDirection) > 0.5f)
            {
                var u = V2.Norm(h.InputDirection);
                float k = RetailInputInfluence ? RetailInputOffset(s, h.MovementSpeed, D, duration) : s.InputOffset(h.MovementSpeed, D, duration);
                targetPosition = new Vector2(targetPosition.X + u.X * k, targetPosition.Y + u.Y * k);
            }
        }

        /// <summary>Retail input offset length (0 unless KnockbackMoveFactor &gt; 0).</summary>
        public static float RetailInputOffset(KnockbackSpec s, float movementSpeed, float distance, float duration)
        {
            if (s.MoveFactor <= 0) return 0f;
            float k = (movementSpeed * duration * 0.4f + distance * 0.15f) * s.MoveFactor;
            return Math.Min(k, 0.5f * distance);
        }

        /// <summary>Displacement object for this hit (P0 = the target's pose now). Not wall-clamped.</summary>
        public static Displacement Create(KnockbackSpec s, KnockbackHit h, int nowMillis)
        {
            Vector2 tp, dir; float dur;
            Plan(s, h, out tp, out dur, out dir);
            var d = Displacement.FromState(s.Def, nowMillis, h.TargetPos, tp, dur);
            d.Direction = dir;
            return d;
        }
    }
}
