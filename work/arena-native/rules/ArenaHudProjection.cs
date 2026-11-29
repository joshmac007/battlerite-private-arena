using System;
using System.Collections.Generic;

// Version 410. Entry payloads contain the native GameObject header and state table.
// Add each to the existing world update with its 14-bit bit-length and padded bytes.
public sealed class ArenaHudEntry
{
    public readonly int Bits;
    public readonly byte[] Data;
    internal ArenaHudEntry(int bits, byte[] data) { Bits = bits; Data = data; }
}

public struct ArenaHudId
{
    public readonly int Index, Generation;
    public ArenaHudId(int index, int generation)
    {
        if (index < 0 || index > 1023 || generation < 1 || generation > 255)
            throw new ArgumentOutOfRangeException("index", "Invalid Arena entity ID or generation.");
        Index = index;
        Generation = generation;
    }
}

public sealed class ArenaHudFrame
{
    public readonly List<ArenaHudEntry> Entries = new List<ArenaHudEntry>();
    public readonly List<ArenaHudId> Destroyed = new List<ArenaHudId>();
}

public sealed class ArenaHudProjection
{
    sealed class Entry
    {
        readonly List<byte> bytes = new List<byte>();
        int bits;
        public void Write(int value, int width)
        {
            if (width < 32 && (value < 0 || (value >> width) != 0)) throw new ArgumentOutOfRangeException("value");
            for (int i = 0; i < width; i++, bits++)
            {
                if ((bits & 7) == 0) bytes.Add(0);
                if ((value & (1 << i)) != 0) bytes[bits >> 3] |= (byte)(1 << (bits & 7));
            }
        }
        public void Id(ArenaHudId id) { Write(id.Index, 10); Write(id.Generation, 8); }
        public void Float(float value)
        {
            Write(0, (8 - (bits & 7)) & 7);
            Write(BitConverter.ToInt32(BitConverter.GetBytes(value), 0), 32);
        }
        public ArenaHudEntry End() { return new ArenaHudEntry(bits, bytes.ToArray()); }
    }

    sealed class Table : Dictionary<int, Action<Entry>>
    {
        public void Set(int slot, int value, int width) { Add(slot, e => e.Write(value, width)); }
        public void Link(int slot, ArenaHudId id) { Add(slot, e => e.Id(id)); }
        public void Time(int slot, int millis, int divisor, int width)
        {
            Set(slot, Math.Min(3600000, Math.Max(0, millis)) / divisor, width);
        }
    }

    readonly ArenaHudId arena;
    readonly ArenaHudId[][] teamActors;
    readonly int teamSize, fogMapObject;
    // GameClient reserves indices >= 895 for locally allocated objects.
    // Authored server phases must pass GameClient's native IsValid lookup.
    const int PhaseA = 90, PhaseB = 91, Fog = 92;
    int serial, fogSerial, phaseMillis;
    int lastTick = -1;
    ArenaHudId phaseId, fogId;
    ArenaMatchPhase previous;
    bool started, fogActive;
    ArenaHudFrame last;

    // fogMapObject is the zero-based index of the stock SuddenDeath object in the map's SMO.
    // Mount Araz - Day = 67. Orman Temple - Night = 34.
    public ArenaHudProjection(int arenaIndex, int arenaGeneration, int bootstrapPhaseIndex,
        int bootstrapPhaseGeneration, int teamSize, int fogMapObject = 67, ArenaHudId[][] teamActors = null)
    {
        if (teamSize != 2 && teamSize != 3) throw new ArgumentOutOfRangeException("teamSize");
        if (fogMapObject < 0 || fogMapObject > 4000) throw new ArgumentOutOfRangeException("fogMapObject");
        arena = new ArenaHudId(arenaIndex, arenaGeneration);
        phaseId = new ArenaHudId(bootstrapPhaseIndex, bootstrapPhaseGeneration);
        if (arenaIndex == bootstrapPhaseIndex || Reserved(arenaIndex) || Reserved(bootstrapPhaseIndex))
            throw new ArgumentException("Reserved Arena phase and fog IDs overlap the initialized world.");
        this.teamSize = teamSize;
        if(teamActors!=null && (teamActors.Length!=2 || teamActors[0].Length!=teamSize || teamActors[1].Length!=teamSize))
            throw new ArgumentException("The arena needs one actor per seat on each team.");
        this.teamActors = teamActors;
        this.fogMapObject = fogMapObject;
    }
    static bool Reserved(int id) { return id >= PhaseA && id <= Fog; }
    static int Wire(ArenaMatchPhase phase)
    {
        switch (phase)
        {
            case ArenaMatchPhase.Elevator: return 277;
            case ArenaMatchPhase.Picking: return 7019;
            case ArenaMatchPhase.PreRound: return 7942;
            case ArenaMatchPhase.Fighting:
            case ArenaMatchPhase.SuddenDeath:
            case ArenaMatchPhase.RoundEnding: return 8760;
            case ArenaMatchPhase.PostRound: return 8831;
            case ArenaMatchPhase.Finished: return 1241;
            default: throw new ArgumentOutOfRangeException("phase");
        }
    }

    static ArenaHudEntry State(ArenaHudId id, int spawnWire, int firstGroup, int lastGroup, Table values, bool components)
    {
        var e = new Entry();
        e.Write(spawnWire == 0 ? 0 : 1, 1);
        if (spawnWire == 0) e.Write(id.Index, 10);
        else { e.Id(id); e.Write(spawnWire, 14); }
        e.Write(1, 1); e.Write(0, 1);
        for (int i = 0; i < lastGroup; i++)
        {
            if (i == firstGroup)
            {
                bool included = false;
                foreach (int slot in values.Keys) if (slot >= firstGroup) included = true;
                e.Write(included ? 1 : 0, 1);
                if (!included) break;
            }
            Action<Entry> output;
            bool present = values.TryGetValue(i, out output);
            e.Write(present ? 1 : 0, 1);
            if (present) output(e);
        }
        e.Write(components ? 1 : 0, 1);
        return e.End();
    }

    ArenaHudEntry Mode(ArenaMatch m)
    {
        var t = new Table();
        // As in the recording, the score becomes visible at PostRound, after the ending delay.
        int count = m.Results.Count - (m.Phase == ArenaMatchPhase.RoundEnding ? 1 : 0);
        int blue = 0, red = 0;
        for (int i = 0; i < count; i++)
        {
            if (m.Results[i].WinningTeam == 1) blue++;
            if (m.Results[i].WinningTeam == 2) red++;
        }
        t.Set(0, count == 0 ? 0 : m.Results[count - 1].WinningTeam, 2);
        t.Set(2, blue, 4); t.Set(4, teamSize, 3); t.Set(5, ArenaRules.RoundSeconds, 10);
        // The native field has a finite 0..15 range. The complete history remains on ArenaMatch.
        t.Set(7, Math.Min(15, m.Round), 4); t.Set(8, red, 4); t.Set(9, ArenaRules.WinsRequired, 4);
        t.Link(10, phaseId);
        // The retail MVP scene and team HUD follow these two roster lists.
        if(teamActors!=null)
            for(int team=0;team<teamActors.Length;team++)
            {
                var actors=teamActors[team];
                t.Add(14+team,e=>{
                    e.Write(actors.Length*2,8);
                    foreach(var actor in actors)e.Id(actor);
                });
            }
        bool gated = m.Phase == ArenaMatchPhase.Elevator || m.Phase == ArenaMatchPhase.Picking || m.Phase == ArenaMatchPhase.PreRound;
        t.Set(23, gated ? 1 : 0, 1);
        t.Set(25, m.Phase == ArenaMatchPhase.PostRound || m.Phase == ArenaMatchPhase.Finished ? 1 : 0, 1);
        return State(arena, 0, 30, 31, t, false);
    }

    ArenaHudEntry Phase(ArenaMatch m, int millis, bool spawn)
    {
        int wire = Wire(m.Phase);
        int count;
        var t = new Table();
        if (wire == 8760)
        {
            count = 9;
            if (spawn)
            {
                t.Set(0, ArenaRules.RoundSeconds * 100, 19);
                t.Time(2, phaseMillis + ArenaRules.RoundSeconds * 1000, 100, 16);
                t.Time(3, phaseMillis, 10, 19); t.Link(5, arena);
                t.Set(8, 1, 1);
            }
            if (m.Phase == ArenaMatchPhase.RoundEnding)
            {
                t.Set(4, (m.LastTick - m.PhaseStartTick) * 100 / ArenaRules.Hz, 12);
                t.Set(7, 1, 1);
            }
        }
        else if (wire == 7019)
        {
            count = 5;
            if (spawn)
            {
                t.Set(0, ArenaRules.PickSeconds, 32);
                t.Time(2, phaseMillis, 10, 19); t.Link(3, arena);
            }
            t.Add(1, e => e.Float((millis - phaseMillis) / 1000f));
        }
        else
        {
            count = wire == 277 ? 4 : wire == 8831 ? 6 : 3;
            t.Time(0, phaseMillis, 10, 19); t.Link(1, arena);
            if (wire == 8831 && m.MatchWinner != 0) t.Set(5, 1, 1);
        }
        return State(phaseId, spawn ? wire : 0, count, count, t, spawn);
    }

    public ArenaHudFrame Advance(ArenaMatch m, int serverMillis)
    {
        if (m == null || m.Round < 1) throw new ArgumentException("Advance ArenaMatch first.", "m");
        if (serverMillis < 0 || serverMillis > 3600000) throw new ArgumentOutOfRangeException("serverMillis");
        if (started && m.LastTick == lastTick) return last;
        if (started && m.LastTick != lastTick + 1) throw new ArgumentException("Project every authoritative tick.");
        var frame = new ArenaHudFrame();
        bool changed = !started || previous != m.Phase;
        bool replace = !started || Wire(previous) != Wire(m.Phase);
        if (replace)
        {
            frame.Destroyed.Add(phaseId);
            phaseId = new ArenaHudId((serial & 1) == 0 ? PhaseA : PhaseB, 1 + ((serial / 2) % 255));
            serial++;
            phaseMillis = serverMillis;
        }
        if (fogActive && (m.Phase != ArenaMatchPhase.SuddenDeath && m.Phase != ArenaMatchPhase.RoundEnding))
        {
            frame.Destroyed.Add(fogId); fogActive = false;
        }
        if (replace || m.Phase == ArenaMatchPhase.Picking || m.Phase == ArenaMatchPhase.RoundEnding)
            frame.Entries.Add(Phase(m, serverMillis, replace));
        if (changed) frame.Entries.Add(Mode(m));
        if (!fogActive && m.Phase == ArenaMatchPhase.SuddenDeath)
        {
            fogId = new ArenaHudId(Fog, 1 + (fogSerial++ % 255));
            var t = new Table();
            t.Set(0, fogMapObject + 1, 12); t.Time(2, serverMillis, 10, 19);
            frame.Entries.Add(State(fogId, 6237, 1, 5, t, true));
            fogActive = true;
        }
        previous = m.Phase; started = true; lastTick = m.LastTick; last = frame;
        return frame;
    }
}

