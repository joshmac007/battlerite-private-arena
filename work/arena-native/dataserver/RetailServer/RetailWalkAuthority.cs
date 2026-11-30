// RetailWalkAuthority: authoritative walking of one champion = the retail per-command movement step #vNb.#E7b::#Ot -> #y7b, server path
// (w7b = true), in the RetailHost core. Per command, all retail:
//   #f.#fe::#Yd (command intake: cast-request states, cast movement fraction #5d/#9d from RecentlyCastAbilities), speed = MovementSpeed
//   STATE at the command frame (#C7b; 0 while IsMovementImpaired) x clamp(fraction), velocity rule (above the cap |v| decays by
//   Friction*dt), position += v*dt unless IsTravelling, body push (DynamicSpatialCollision.SolvePosition, skipped when IsImmaterial),
//   wall slide (StaticCollisionSolver.SolveSlideCollision, SpawnBlock toggled by the command flag).
// The host owns the inputs the retail server took from other systems: MovementSpeed (buff fold), Friction (mount buff), external
// IsMovementImpaired (CC), displacement poses (SetPose). Position / Velocity / LastCommandTime are copied out after every command.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using DataHost.Movement;
using MathCore;

namespace DataHost.RetailServer
{
    public sealed class RetailWalkAuthority
    {
        readonly RetailChampion c; readonly RetailHost h;
        public Vector2 Position, Velocity, InputDirection;
        public float LastCommandTime;
        /// <summary>Host inputs; NaN = keep the retail state value (Character data defaults: MovementSpeed per champion, Acceleration 150, Friction 30).</summary>
        public float MovementSpeed = float.NaN, Friction = float.NaN, Acceleration = float.NaN;
        /// <summary>External IsMovementImpaired (CC); the cast's own impairment (#ZX, CanMoveWhileCasting False) is applied by the retail code.</summary>
        public bool Impaired;
        /// <summary>Command flag #Xd.#b: collide with SpawnBlock geometry (round start gates).</summary>
        public bool SpawnBlock;
        public long StepTicks, Commands;
        readonly int hPos, hVel, hSpeed, hFric, hAcc, hImp, hWIdx, hWSlot, hWCnt, hLct, hInput;

        internal RetailWalkAuthority(RetailChampion champ)
        {
            c = champ; h = champ.Host;
            hPos = h.H("Position"); hVel = h.H("Velocity"); hSpeed = h.H("MovementSpeed"); hFric = h.H("Friction"); hAcc = h.H("Acceleration"); hImp = h.H("IsMovementImpaired");
            hWIdx = h.H("WantsToCastIndex"); hWSlot = h.H("WantsToCastSlot"); hWCnt = h.H("WantsToCastCounter"); hLct = h.H("LastCommandTime"); hInput = h.H("InputDirection");
            Position = h.GetV(c.Id, hPos); Velocity = h.GetV(c.Id, hVel);
        }

        /// <summary>Teleport / displacement result: write the pose into the retail state.</summary>
        public void SetPose(Vector2 position, Vector2 velocity)
        {
            Position = position; Velocity = velocity;
            h.SetV(c.Id, hPos, position); h.SetV(c.Id, hVel, velocity);
        }

        /// <summary>Execute one client command (MoveCommand.Time = the command's end time, i.e. the LastCommandTime it stamps).</summary>
        public Vector2 Execute(MoveCommand cmd)
        {
            long t0 = Stopwatch.GetTimestamp();
            var id = c.Id;
            if (!float.IsNaN(MovementSpeed)) h.SetF(id, hSpeed, MovementSpeed);
            if (!float.IsNaN(Friction)) h.SetF(id, hFric, Friction);
            float acc = float.IsNaN(Acceleration) ? h.GetF(id, hAcc) : Acceleration;
            bool restoreImp = false;
            if (Impaired && !h.GetB(id, hImp)) { h.SetB(id, hImp, true); restoreImp = true; }
            // the command carries the champion's current cast request unchanged (no new WantsToCastCounter): casts go through RetailCastAuthority
            var oc = h.MakeCommand(cmd.Time - cmd.Dt, cmd.Dt, acc, h.CurrentFrame(), cmd.Input, 0, h.GetF(id, hSpeed), 1f, 1f,
                h.GetI(id, hWIdx), h.GetI(id, hWSlot), h.GetI(id, hWCnt));
            if (SpawnBlock) oc = WithSpawnBlock(oc);
            h.Ot(oc, id);
            if (restoreImp) h.SetB(id, hImp, false);
            Position = h.GetV(id, hPos); Velocity = h.GetV(id, hVel);
            LastCommandTime = cmd.Time; InputDirection = Impaired ? new Vector2(0, 0) : cmd.Input;
            StepTicks += Stopwatch.GetTimestamp() - t0; Commands++;
            return Position;
        }

        public Vector2 Step(IList<MoveCommand> commands) { if (commands != null) for (int i = 0; i < commands.Count; i++) Execute(commands[i]); return Position; }

        static System.Reflection.FieldInfo spawnFlag;
        object WithSpawnBlock(object oc)
        {
            // rare path (round start): set #Xd.#b on the boxed command
            if (spawnFlag == null) spawnFlag = Oracle.RetailWorld.Fields(h.XdT, typeof(bool))[1];
            var xdF = Array.Find(h.OcT.GetFields(Oracle.RetailWorld.All), f => f.FieldType == h.XdT);
            var xd = xdF.GetValue(oc); spawnFlag.SetValue(xd, true); xdF.SetValue(oc, xd); return oc;
        }

        public double MicrosPerCommand { get { return Commands == 0 ? double.NaN : StepTicks * 1e6 / Stopwatch.Frequency / Commands; } }
    }
}
