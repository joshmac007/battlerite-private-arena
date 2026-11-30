// Command-driven character walking (specs/movement.md section 2): the server executes queued client commands, each with its
// own dt (LastCommandTime advances by the command dt), blends Velocity toward Input*MovementSpeed with the synced
// Acceleration (150) and Friction (20 or 30), and moves with the retail slide solver (radius 0.6, ignore 511 & ~CollisionFlags).
using System;
using System.Collections.Generic;
using DataHost.Components;
using MathCore;

namespace DataHost.Movement
{
    /// <summary>One client input command: normalized input direction, its dt and the client time it stamps into LastCommandTime.</summary>
    public struct MoveCommand
    {
        public Vector2 Input; public float Dt; public float Time;
        public MoveCommand(Vector2 input, float dt, float time) { Input = input; Dt = dt; Time = time; }
    }

    public enum VelocityBlend
    {
        /// <summary>Input held: v += clampLen(Input*Speed - v, (Acceleration - Friction)*dt). No input: v -= min(|v|, Friction*dt) v̂.</summary>
        NetAcceleration,
        /// <summary>Input held: v moves toward Input*Speed by Acceleration*dt. No input: friction as above.</summary>
        MoveTowards,
        /// <summary>Retail #E7b::#y7b: v += Input*Acceleration*dt; |v| -= Friction*dt; clamp to Speed only when |v| was at or below Speed before
        /// the command (above the cap the speed decays by Friction*dt per command).</summary>
        AccelerateThenFriction,
    }

    /// <summary>Walking state of one character (the synced NetworkMovement fields that walking writes).</summary>
    public sealed class Locomotion
    {
        /// <summary>Gate (outputs/Data host - movement gate.json, locomotion.byVelocityBlend): AccelerateThenFriction fits best (turn ticks 25% vs 1%).</summary>
        public static VelocityBlend Blend = VelocityBlend.AccelerateThenFriction;
        /// <summary>Position integrates the post-update velocity (true) or the velocity before the command (false).</summary>
        public static bool IntegrateNewVelocity = true;
        /// <summary>AccelerateThenFriction: |v| counts as above the cap (retail overspeed decay) only when it exceeds MovementSpeed by more than this
        /// (m/s). 0 = bit-exact retail #y7b, where a float hair above the cap (normalize*speed rounding) also takes the decay branch (the 3.75/2.75
        /// dips in turns). Default 0.01 tolerates states seeded from wire-quantized Velocity (MovementGate open loop: 0 drops the position pass
        /// from 75.9% to 74.4% because a quantized |v| 3.7501 decays to 2.75); a real overspeed (haste end 5.2 -&gt; 4.2) still decays.</summary>
        public static float OverspeedEpsilon = 0.01f;
        /// <summary>Retail #E7b: the casting move fraction scales both the speed cap and the acceleration (oracle-findings §4), so a
        /// cast that stops the hero (fraction 0) leaves only Friction decay; with unscaled acceleration the held input still turned v.</summary>
        public static bool ScaleAccelerationByFactor = true;

        public Vector2 Position, Velocity, InputDirection;
        /// <summary>Friction: synced state, 30 on foot, 20 while IsMounted (gate: 66/66 switches coincide with IsMounted).</summary>
        public float MovementSpeed = 3.75f, Acceleration = 150f, Friction = 30f, LastCommandTime;
        /// <summary>The champion's own MapCollisionRadius state (0.5/0.55/0.6/0.7), not the Character default 0.6.</summary>
        public float Radius = 0.6f;
        /// <summary>PhysicsCollisionRadius state (0.5/0.55/0.6/0.65/0.7) and Mass state (1 for champions) for body-vs-body push.</summary>
        public float PhysicsRadius = 0.6f, Mass = 1f;
        /// <summary>Identifier matching PhysicsBody.Id (so SolvePosition skips self); -1 disables self-skip match.</summary>
        public int BodyId = -1;
        /// <summary>IsImmaterial: skips DynamicSpatialCollision.SolvePosition (#vNb.#E7b::#j3b).</summary>
        public bool Immaterial;
        /// <summary>Movement multiplier while casting (cast movement fraction, cast-pipeline R12); 1 when free.</summary>
        public float SpeedFactor = 1f;
        public int CollisionFlags = CollisionBits.CharacterDefault;
        /// <summary>IsMovementImpaired / a displacement holds the character: input ignored (commands still advance LastCommandTime).</summary>
        public bool Impaired;
        public WallResponse Walls = WallResponse.Slide;
        public bool LastHitWall;

        /// <summary>Execute one command (velocity blend, then slide-collided move). Returns the new position.</summary>
        public Vector2 Execute(MoveCommand c, IMovementMap map) { return Execute(c, map, null); }

        /// <summary>Execute one command with retail per-command body push (#vNb.#E7b::#y7b -&gt; #j3b -&gt; #i3b).</summary>
        public Vector2 Execute(MoveCommand c, IMovementMap map, IList<PhysicsBody> bodies)
        {
            LastCommandTime = c.Time;
            InputDirection = Impaired ? new Vector2(0, 0) : c.Input;
            if (c.Dt <= 0) return Position;
            var v0 = Velocity;
            float f = Math.Max(0f, Math.Min(1f, SpeedFactor));
            Velocity = NextVelocity(Velocity, InputDirection, MovementSpeed * SpeedFactor, ScaleAccelerationByFactor ? Acceleration * f : Acceleration, Friction, c.Dt);
            var v = IntegrateNewVelocity ? Velocity : v0;
            var to = new Vector2(Position.X + v.X * c.Dt, Position.Y + v.Y * c.Dt);
            if (bodies != null && bodies.Count > 0 && !Immaterial && Mass > 0f && PhysicsRadius > 0f)
                to = BodyPush.SolvePosition(BodyId, to, PhysicsRadius, Mass, bodies);
            bool hit = false;
            Position = map != null ? map.Move(Position, to, Radius, CollisionFlags, Walls, out hit) : to;
            LastHitWall = hit;
            return Position;
        }

        public static Vector2 NextVelocity(Vector2 v, Vector2 input, float speed, float accel, float friction, float dt)
        {
            float il = V2.Len(input);
            switch (Blend)
            {
                case VelocityBlend.AccelerateThenFriction:
                    {
                        // Retail #vNb.#E7b::#y7b velocity rule (single precision; specs/oracle-findings.md §3, Oracle/ProbeLocomotion.cs:
                        // transcription matches the retail function to 1e-6). Above the cap (|v| > speed before the command, e.g. a haste
                        // ended) the speed is kept and decays by Friction*dt per command instead of snapping to the cap.
                        float vx = v.X, vy = v.Y;
                        float v0 = (float)Math.Sqrt(vx * vx + vy * vy);
                        vx += input.X * accel * dt; vy += input.Y * accel * dt;
                        float v1 = (float)Math.Sqrt(vx * vx + vy * vy);
                        if (v1 > 0f)
                        {
                            bool over = v0 > speed + OverspeedEpsilon;
                            if (v1 > speed && over) v1 = v0;
                            v1 -= friction * dt;
                            if (v1 > speed && !over) v1 = speed; else if (v1 <= 0f) v1 = 0f;
                            float n = (float)Math.Sqrt(vx * vx + vy * vy);
                            vx = vx / n * v1; vy = vy / n * v1;
                        }
                        return new Vector2(vx, vy);
                    }
                default:
                    if (il < 1e-4f) return ApplyFriction(v, friction * dt);
                    {
                        var target = new Vector2(input.X * speed, input.Y * speed);
                        var d = new Vector2(target.X - v.X, target.Y - v.Y);
                        float dl = V2.Len(d);
                        float maxStep = (Blend == VelocityBlend.NetAcceleration ? accel - friction : accel) * dt;
                        if (dl <= maxStep || dl == 0) return target;
                        return new Vector2(v.X + d.X * maxStep / dl, v.Y + d.Y * maxStep / dl);
                    }
            }
        }

        static Vector2 ApplyFriction(Vector2 v, float drop)
        {
            float l = V2.Len(v);
            if (l <= drop || l == 0) return new Vector2(0, 0);
            return new Vector2(v.X * (l - drop) / l, v.Y * (l - drop) / l);
        }

        /// <summary>
        /// Split one tick's command time (ΔLastCommandTime) into equal client commands of about <paramref name="nominalDt"/>
        /// (a tick that catches up after a missing command executes two). Used when only per-tick totals are known.
        /// </summary>
        public static int CommandsFor(float dLastCommandTime, float nominalDt = 1f / 30f)
        {
            if (dLastCommandTime <= 1e-5f) return 0;
            return Math.Max(1, (int)Math.Round(dLastCommandTime / nominalDt));
        }
    }
}
