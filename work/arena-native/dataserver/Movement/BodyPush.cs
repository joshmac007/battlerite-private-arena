// Retail body-vs-body collision push: CollisionLibrary.DynamicSpatialCollision<T>.SolvePosition
// (proven bit-exact 0.0000000 max error in Oracle/ProbeBodyPush.cs) and the #vNb.#b::#j3b wall re-check.
//
// Retail runs SolvePosition in two places per server tick:
//   1. Per walking input command (#vNb.#E7b::#y7b -> #j3b): after pos += v*dt, against the spatial grid built at the end of
//      the previous tick (#b::#h3b), skipped if mover IsImmaterial; then #i3b runs SolveSlideCollision(from, pos, MapRadius).
//      (Velocity is untouched.)
//   2. Once per tick at the end of movement (#vNb.#b::#h3b -> #j3b -> #k3b): rebuilds the grid from every live entity with
//      PhysicsCollisionRadius and !IsImmaterial (allies and enemies; dead and stealth/immaterial buffs have IsImmaterial=true),
//      then runs SolvePosition simultaneously for each player-controlled Mass > 0 body and clamps any push into map walls via
//      CheckThickLineCollision -> CollisionPoint + CollisionNormal * (MapCollisionRadius + 0.0005f).
using System;
using System.Collections.Generic;
using MathCore;

namespace DataHost.Movement
{
    /// <summary>One solid physics body in DynamicSpatialCollision (PhysicsCollisionRadius state, Mass state).</summary>
    public struct PhysicsBody
    {
        public int Id;
        public Vector2 Position;
        public float Radius;
        public float Mass;

        public PhysicsBody(int id, Vector2 position, float radius, float mass)
        {
            Id = id; Position = position; Radius = radius; Mass = mass;
        }
    }

    public static class BodyPush
    {
        /// <summary>
        /// Exact transcription of CollisionLibrary.DynamicSpatialCollision&lt;T&gt;.SolvePosition(entity, pos, radius, mass).
        /// Single-pass simultaneous sum over all overlapping bodies (self skipped, dist == 0 skipped).
        /// Mass split: other.Mass &lt;= 0 (immovable) -&gt; 1.0; else ratio = mass/other.Mass, inv = 1/ratio,
        /// factor = (inv / (inv + ratio)) / 2 = 0.5 * m2^2 / (m1^2 + m2^2) (0.25 for equal masses).
        /// </summary>
        public static Vector2 SolvePosition(int selfId, Vector2 pos, float radius, float mass, IList<PhysicsBody> bodies)
        {
            if (bodies == null || bodies.Count == 0) return pos;
            float ox = 0f, oy = 0f;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (b.Id == selfId) continue;
                float rSum = radius + b.Radius;
                float dx = b.Position.X - pos.X;
                float dy = b.Position.Y - pos.Y;
                float distSq = dx * dx + dy * dy;
                if (rSum * rSum < distSq) continue;
                float dist = (float)Math.Sqrt((double)distSq);
                if (dist == 0f) continue;
                float pen = dist - rSum;
                float factor;
                if (b.Mass <= 0f) factor = 1f;
                else
                {
                    float ratio = mass / b.Mass;
                    float inv = 1f / ratio;
                    factor = (inv / (inv + ratio)) / 2f;
                }
                ox += (dx / dist) * pen * factor;
                oy += (dy / dist) * pen * factor;
            }
            return new Vector2(pos.X + ox, pos.Y + oy);
        }

        /// <summary>Retail #vNb.#b::#j3b step: SolvePosition then wall clamp with MapCollisionRadius + 0.0005f.</summary>
        public static Vector2 Resolve(int selfId, Vector2 pos, float physRadius, float mass, float mapRadius, int collideFlags, IList<PhysicsBody> bodies, IMovementMap map)
        {
            var pushed = SolvePosition(selfId, pos, physRadius, mass, bodies);
            if (pushed.X == pos.X && pushed.Y == pos.Y) return pos;
            return map != null ? map.ClampPush(pos, pushed, mapRadius, collideFlags) : pushed;
        }
    }
}
