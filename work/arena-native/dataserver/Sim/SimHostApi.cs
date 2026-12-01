// Host bridge API for MatchSim (live host needs): removal payloads as retail, round reset, fixed hero ids (AddChampion entityIndex/
// entityGeneration), spawn-gate / geometry control, sudden death, cancel input, owner HUD data, pickup-site feed.
//
// Removal payloads (untyped tables; hashes and order from the legacy writer combat/ArenaStockFrames.cs ArenaWriteCombatRemovals, which the
// private clients accept, and Movement.RemovalPayload / Strikes.AreaDef for the expiry keys):
//   projectile hit       Target(GameObjectId) , FlightSeconds -845891075 (Float)
//   projectile pierce    -1157246415 last target (GameObjectId), 1661145854 pierce count (Byte), -845891075 (Float)
//   projectile range end -845891075 (Float), -1913042087 miss flag (Bool true)
//   projectile wall      -6723727 (Bool true), 262886846 point (Vector2), -1404948945 normal (Vector2)
//   expiry (DestroyAfterDuration displacement or buff)  -1194366619 (Bool true)   [Movement.RemovalPayload.Expired]
//   dash stopped on a character  -462451296 (Bool true)                         [Movement.RemovalPayload.DashHit]
//   area Ticks done      -1711836732 (Bool true)                                [Strikes.AreaDef.TicksRemovalKey]
//   buff replaced        -103042966 (Bool true), 236468642 replacement (GameObjectId)
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Cast;
using DataHost.Components;
using DataHost.Effects;
using DataHost.Movement;
using DataHost.Strikes;
using DataHost.RetailServer;
using Gameplay;
using MathCore;

namespace DataHost.Sim
{
    /// <summary>Owner HUD view of one ability slot (host writes it into the owner's AbilityStateSystem).</summary>
    public struct SlotHud
    {
        public int Slot, AbilityType, CooldownReadyTick, Charges, MaxCharges, RecastAbility, RecastExpireTick;
        public double CooldownRemainingSeconds;
    }

    public sealed partial class MatchSim
    {
        // ------------------------------------------------------------------ (c) removal payloads
        public const int HashFlight = -845891075, HashMiss = -1913042087, HashPierceTarget = -1157246415, HashPierceCount = 1661145854,
            HashWall = -6723727, HashWallPoint = 262886846, HashWallNormal = -1404948945, HashReplaced = -103042966, HashReplacement = 236468642;
        public static readonly int HashTarget = StunShared.MurMurHash3.Hash("Target");
        /// <summary>Send removal payloads (default on). Off = bare removals (diagnostics).</summary>
        public bool RemovalPayloads = true;

        static RemovalField RF(int hash, GameValue v) { return new RemovalField { Hash = hash, Type = v.Type, Value = v }; }
        static GameValue Id(EntityId id) { return GameValue.Create<Gameplay.GameObjects.GameObjectId>(new Gameplay.GameObjects.GameObjectId((uint)id.Index, (byte)id.Generation)); }
        static RemovalRecord Rec(params RemovalField[] f) { var r = new RemovalRecord(); r.Fields.AddRange(f); r.HasPayload = f.Length > 0; return r; }

        RemovalRecord RemovalPayloadFor(SimObject o, string why)
        {
            if (!RemovalPayloads || o == null) return null;
            if (o.Kind == ObjKind.Projectile && o.P != null && o.P.Removal != null)
            {
                var rm = o.P.Removal; var fl = GameValue.Create<float>(rm.ElapsedSeconds);
                switch (rm.Kind)
                {
                    case RemovalKind.Hit: return Rec(RF(HashTarget, Id(rm.Target)), RF(HashFlight, fl));
                    case RemovalKind.Pierce: return Rec(RF(HashPierceTarget, Id(rm.Target)), RF(HashPierceCount, GameValue.Create<byte>((byte)Math.Min(255, rm.PierceCount))), RF(HashFlight, fl));
                    case RemovalKind.RangeEnd: return Rec(RF(HashFlight, fl), RF(HashMiss, GameValue.Create<bool>(true)));
                    case RemovalKind.Wall: return Rec(RF(HashWall, GameValue.Create<bool>(true)), RF(HashWallPoint, GameValue.Create<Vector2>(rm.WallPoint)), RF(HashWallNormal, GameValue.Create<Vector2>(rm.WallNormal)));
                }
                return null;
            }
            if (o.Kind == ObjKind.Displacement)
            {
                if (why == "displacement:Expired" && (o.Type.Bool("DestroyAfterDuration") || o.Type.Is(DisplacementDef.KnockbackId))) return Rec(RF(RemovalPayload.Expired, GameValue.Create<bool>(true)));
                if (why == "DashHit" || why == "displacement:Hit") return Rec(RF(RemovalPayload.DashHit, GameValue.Create<bool>(true)));
                return null;
            }
            if (o.Kind == ObjKind.Area && o.A != null && o.A.Def.DestroyAfterTicks && o.A.Pulses >= o.A.Def.TickCount) return Rec(RF(AreaDef.TicksRemovalKey, GameValue.Create<bool>(true)));
            return null;
        }

        RemovalRecord BuffRemovalPayload(BuffInstance b, BuffEvent ev)
        {
            if (!RemovalPayloads) return null;
            if (ev.Reason == RemoveReason.Expired && b.Def.DestroyAfterDuration) return Rec(RF(RemovalPayload.Expired, GameValue.Create<bool>(true)));
            if (ev.Reason == RemoveReason.Replaced && ev.ReplacedBy != null)
            {
                SimObject nb; if (buffObjects.TryGetValue(ev.ReplacedBy, out nb) && nb.Net != null) return Rec(RF(HashReplaced, GameValue.Create<bool>(true)), RF(HashReplacement, Id(nb.Id)));
            }
            return null;
        }

        // ------------------------------------------------------------------ (a) round reset
        /// <summary>New round on the same sim: every object, buff, displacement, pickup and orb is removed (entities sent as removals),
        /// champions are revived at their spawn positions with round-start vitals (Vitals.ResetForRound), fresh cast pipelines (cooldowns,
        /// charges, recast windows, chains) and Rage; shard sites restart their spawn timers. positions: seat -> spawn point.</summary>
        public void ResetRound(IDictionary<int, Vector2> positions)
        {
            SimData.ResetKits();
            foreach (var o in Objects.ToList()) Kill(o, "removed", silent: true);
            Objects.Clear();
            var evs = new List<BuffEvent>();
            foreach (var c in Champions) Buffs.RemoveAllOn(c, RemoveReason.External, evs);
            HandleList(evs, null, null);
            foreach (var kv in recastEntities.ToList()) if (kv.Value != null && World != null) World.Remove(kv.Value);
            recastEntities.Clear(); counterRecastOpened.Clear(); dashTouchedEnemy.Clear();
            foreach (var o in SoulOrbs) if (!o.Taken && o.Net != null && World != null) World.Remove(o.Net);
            SoulOrbs.Clear();
            foreach (var s in PickupSites) { var sp = s.Type.TypeRef("Spawner"); s.AvailableAtMs = NowMs + (int)Math.Round((sp != null ? sp.Single("SpawnTime", 25) : s.RespawnSeconds) * 1000); }
            pulseObjects.Clear(); channelPulseAt.Clear(); beams.Clear(); suddenDeath.Clear(); shieldExpiry.Clear(); shieldByBuff.Clear();
            preMoveExternalSpeed.Clear(); stepCount = 0;
            foreach (var c in Champions)
            {
                c.Motion.Add(null); c.DisplacementNow = null; c.DisplacementEntity = null; c.MotionFlags = default(MotionFlags);
                Vector2 p; if (positions != null && positions.TryGetValue(c.Seat, out p)) { c.Position = c.PrevPosition = p; c.Walk.Position = p; c.Walk.Velocity = new Vector2(0, 0); }
                c.V.ResetForRound(); c.Dead = false; c.Stats.Flag(StatNames.IsDead).Base = ModValue.Bool(false);
                c.BuffUnHitable = false; c.BuffImmaterial = false; c.PrevImmaterial = false; c.Walk.Immaterial = false;
                var model = c.Cast.Model;
                c.Cast = AbilitySystem.ForCharacter(c.Lib, c.Type.Id, model); c.EventCursor = 0; c.PressLog.Clear();
                ApplyLoadoutToCast(c);
                if (c.Pipe is LibraryCastPipeline || c.Pipe == null) c.Pipe = new LibraryCastPipeline(c.Cast);   // retail authority keeps its own state
                if (c.Cast.Charged != null) c.Cast.SetChargedReady(Tick, true);
                c.Fields = default(CastFields); c.MoveFraction = 1; c.ExternalCC = CCFlags.None; c.DamageDone = c.HealingDone = 0;
            }
        }

        // ------------------------------------------------------------------ (d) geometry, sudden death, cancel
        /// <summary>Spawn barriers (SpawnBlock) up during the countdown, down in the fight (projectile map + throw clamp map).</summary>
        public void SetSpawnBarriers(bool up) { Data.Map.SetCollision(MapGeometry.SpawnBlock, up); Data.StrikeMap.SpawnBarriersUp = up; }
        /// <summary>Switch one map polygon off for projectiles and movement (spawn gates). There is no per-polygon re-enable in the map libraries.</summary>
        public void DisableGeometry(int geometryId) { Data.Map.DisableGeometry(geometryId); Data.MoveMap.DisableGeometry(geometryId); }
        /// <summary>Sudden death: SuddenDeathDebuff on every living champion (its Pure damage ticks run in StepEnvironment).</summary>
        public void StartSuddenDeath(double duration = 9999)
        {
            var t = Data.Catalog.Find("SuddenDeathDebuff"); if (t == null) return;
            foreach (var c in Champions.Where(x => !x.Dead)) ApplyExternalBuff(c, t.Id, duration);
        }
        /// <summary>Cancel / interrupt input for a seat (windup or channel).</summary>
        public void CancelCast(int seat) { var c = Champion(seat); if (c != null) { c.Pipe.Interrupt(Tick, "cancel"); Gap("cancelInput"); } }

        // ------------------------------------------------------------------ (e) owner HUD
        public List<SlotHud> Hud(int seat)
        {
            var c = Champion(seat); var res = new List<SlotHud>(); if (c == null) return res;
            foreach (var s in c.Cast.Slots)
            {
                var d = s.Replacement ?? s.Base;
                res.Add(new SlotHud { Slot = s.Index, AbilityType = d.TypeId, CooldownReadyTick = s.CooldownReadyTick, Charges = s.Charges, MaxCharges = s.MaxCharges,
                    RecastAbility = s.Recast != null ? s.Recast.TypeId : 0, RecastExpireTick = s.RecastExpireTick,
                    CooldownRemainingSeconds = s.CooldownReadyTick > Tick && s.CooldownReadyTick != int.MaxValue ? (s.CooldownReadyTick - Tick) / 30.0 : 0 });
            }
            return res;
        }
        /// <summary>Owner resources for the HUD: Rage (charged ability or Vitals), RageTickTimer, Energy.</summary>
        public void Resources(int seat, out int rage, out double rageTimer, out double energy)
        {
            var c = Champion(seat); rage = 0; rageTimer = 0; energy = 0; if (c == null) return;
            if (c.Cast.Charged != null) { rage = c.Fields.Rage ? 1 : 0; rageTimer = c.Fields.RageTickTimer; } else { rage = c.V.Rage; rageTimer = c.V.RageTickTimer; }
            energy = c.V.Energy;
        }

        // ------------------------------------------------------------------ (f) pickup feed
        public void ClearPickupSites() { PickupSites.Clear(); }
    }
}
