// Backend switch for MatchSim (Sim agent adopts; MatchSim.cs is not edited here).
//
// MatchSim today holds `AbilitySystem Cast` and `Locomotion Walk` per SimChampion and calls, per tick:
//   Cast.Press(slot, tick, aimX, aimY, ex, force, seeded) / Cast.Interrupt / Cast.Step(tick, StatusFlags) -> CastFields, Cast.Events (cursor),
//   Cast.MovementFraction, Cast.Current; Walk.MovementSpeed/SpeedFactor/Impaired/Friction then Walk.Execute(MoveCommand, map).
// ICastPipeline / IWalkPipeline carry exactly that surface. Adoption = change the two field types, create them with CastBackends.Create*,
// and keep everything else (event switch, Release spawning) as is:
//
//   // process start, before any Gameplay type loads (Main of the host exe):
//   if (CastBackends.RetailRequested) RetailHost.InstallResolver(gameRoot);
//   // AddChampion:
//   c.Cast = CastBackends.CreateCast(lib, characterTypeId, model, out c.Walk);      // retail: one RetailChampion behind both
//   // StepCast: unchanged; additionally per seat input: (c.Cast as RetailCastPipeline)?.SetLatency(inp.LatencyMs)
//
// Library-only AbilitySystem features MatchSim uses (SetChargedReady, GrantRecast, NotifyHit/CooldownBooster, Slots, recast windows) have
// no retail-side equivalent in the shipped code (RageTicker, RecastBuff and CooldownBooster are server components that were not shipped);
// RetailCastPipeline exposes them as no-ops / null so MatchSim's calls compile, and MatchSim should keep those features on the library
// path (see open issues in the gate report).
using System;
using System.Collections.Generic;
using DataHost.Cast;
using DataHost.Movement;
using MathCore;

namespace DataHost.RetailServer
{
    public interface ICastPipeline
    {
        List<CastEvent> Events { get; }
        CastFields Fields { get; }
        double MovementFraction { get; }
        AbilityDef Current { get; }
        void Press(int slotIndex, int tick, float aimX = 0, float aimY = 0, bool ex = false, int forceAbility = 0, bool seeded = false);
        void Interrupt(int tick, string reason);
        CastFields Step(int tick, StatusFlags f);
        /// <summary>The library AbilitySystem when this pipeline is (or wraps) one, else null (charged / recast / booster APIs).</summary>
        AbilitySystem Library { get; }
    }

    public interface IWalkPipeline
    {
        Vector2 Position { get; set; }
        Vector2 Velocity { get; set; }
        Vector2 InputDirection { get; }
        float LastCommandTime { get; set; }
        float MovementSpeed { get; set; }
        float Friction { get; set; }
        /// <summary>Library only (cast movement fraction from AbilitySystem.MovementFraction); the retail step computes it itself.</summary>
        float SpeedFactor { get; set; }
        bool Impaired { get; set; }
        Vector2 Execute(MoveCommand c, IMovementMap map);
    }

    public sealed class LibraryCastPipeline : ICastPipeline
    {
        public readonly AbilitySystem Sys;
        public LibraryCastPipeline(AbilitySystem sys) { Sys = sys; }
        public List<CastEvent> Events { get { return Sys.Events; } }
        public CastFields Fields { get { return Sys.Fields; } }
        public double MovementFraction { get { return Sys.MovementFraction; } }
        public AbilityDef Current { get { return Sys.Current; } }
        public AbilitySystem Library { get { return Sys; } }
        public void Press(int s, int t, float x = 0, float y = 0, bool ex = false, int f = 0, bool seeded = false) { Sys.Press(s, t, x, y, ex, f, seeded); }
        public void Interrupt(int t, string r) { Sys.Interrupt(t, r); }
        public CastFields Step(int t, StatusFlags f) { return Sys.Step(t, f); }
    }

    public sealed class RetailCastPipeline : ICastPipeline
    {
        public readonly RetailChampion Champion;
        public RetailCastPipeline(RetailChampion c) { Champion = c; }
        RetailCastAuthority A { get { return Champion.Cast; } }
        public List<CastEvent> Events { get { return A.Events; } }
        public CastFields Fields { get { return A.Fields; } }
        public double MovementFraction { get { return 1; } }
        public AbilityDef Current { get { return A.Current; } }
        public AbilitySystem Library { get { return null; } }
        public void Press(int s, int t, float x = 0, float y = 0, bool ex = false, int f = 0, bool seeded = false) { A.Press(s, t, x, y, ex, f, seeded); }
        /// <summary>Press from a client input frame: slot (1-based) + the client cast counter (#Xd.#c); re-sent counters are ignored.</summary>
        public void PressFromClient(int slot, int tick, float aimX, float aimY, int clientCounter) { A.Press(slot, tick, aimX, aimY, false, 0, false, clientCounter); }
        public void Interrupt(int t, string r) { A.Interrupt(t, r); }
        public CastFields Step(int t, StatusFlags f) { return A.Step(t, f); }
        /// <summary>Character.Latency from the transport round trip (ms); retail clamps the compensation at MaxLatencyCompensation 0.15 s.</summary>
        public void SetLatency(float ms) { if (ms >= 0) A.LatencySeconds = ms / 1000f; }
        public RetailSlotState Slot(int slot) { return A.Slot(slot); }
    }

    public sealed class LibraryWalkPipeline : IWalkPipeline
    {
        public readonly Locomotion L = new Locomotion();
        public Vector2 Position { get { return L.Position; } set { L.Position = value; } }
        public Vector2 Velocity { get { return L.Velocity; } set { L.Velocity = value; } }
        public Vector2 InputDirection { get { return L.InputDirection; } }
        public float LastCommandTime { get { return L.LastCommandTime; } set { L.LastCommandTime = value; } }
        public float MovementSpeed { get { return L.MovementSpeed; } set { L.MovementSpeed = value; } }
        public float Friction { get { return L.Friction; } set { L.Friction = value; } }
        public float SpeedFactor { get { return L.SpeedFactor; } set { L.SpeedFactor = value; } }
        public bool Impaired { get { return L.Impaired; } set { L.Impaired = value; } }
        public Vector2 Execute(MoveCommand c, IMovementMap map) { return L.Execute(c, map); }
    }

    /// <summary>Retail walking. The map argument is ignored: the retail core's StaticCollisionSolver holds the map (RetailHost.W.LoadMap).
    /// Setting Position/Velocity writes the retail state (teleport, displacement end).</summary>
    public sealed class RetailWalkPipeline : IWalkPipeline
    {
        readonly RetailWalkAuthority w;
        public RetailWalkPipeline(RetailWalkAuthority walk) { w = walk; }
        public Vector2 Position { get { return w.Position; } set { w.SetPose(value, w.Velocity); } }
        public Vector2 Velocity { get { return w.Velocity; } set { w.SetPose(w.Position, value); } }
        public Vector2 InputDirection { get { return w.InputDirection; } }
        public float LastCommandTime { get { return w.LastCommandTime; } set { w.LastCommandTime = value; } }
        public float MovementSpeed { get { return w.MovementSpeed; } set { w.MovementSpeed = value; } }
        public float Friction { get { return w.Friction; } set { w.Friction = value; } }
        public float SpeedFactor { get; set; }
        public bool Impaired { get { return w.Impaired; } set { w.Impaired = value; } }
        public Vector2 Execute(MoveCommand c, IMovementMap map) { return w.Execute(c); }
    }

    public static class CastBackends
    {
        /// <summary>DATAHOST_CAST=retail selects the retail authorities.</summary>
        public static bool RetailRequested { get { return string.Equals(Environment.GetEnvironmentVariable("DATAHOST_CAST"), "retail", StringComparison.OrdinalIgnoreCase); } }
        static RetailHost host;
        /// <summary>The process-wide retail core (created on first use; RetailHost.InstallResolver must have run).</summary>
        public static RetailHost Host(string gameRoot, string mapGuid = null)
        {
            if (host == null) host = mapGuid == null ? RetailHost.Create(gameRoot) : RetailHost.Create(gameRoot, mapGuid);
            return host;
        }

        /// <summary>Cast + walk pipelines for one champion. retail: both share one RetailChampion (the cast's movement fraction and
        /// IsMovementImpaired reach the walk step inside the retail code).</summary>
        public static ICastPipeline CreateCast(AbilityLibrary lib, int characterTypeId, CastModel model, out IWalkPipeline walk, bool? retail = null,
            string gameRoot = @"D:\Steam\steamapps\common\Battlerite", int team = 1, float x = 0, float y = 0)
        {
            if (retail ?? RetailRequested)
            {
                RetailType t; if (!lib.Catalog.TryGet(characterTypeId, out t)) throw new ArgumentException("unknown character " + characterTypeId);
                var ch = Host(gameRoot).AddChampion(t.Name, team, x, y, lib);
                walk = new RetailWalkPipeline(ch.Walk);
                return new RetailCastPipeline(ch);
            }
            walk = new LibraryWalkPipeline();
            return new LibraryCastPipeline(AbilitySystem.ForCharacter(lib, characterTypeId, model));
        }
    }
}
