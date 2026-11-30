using System;
using System.Collections.Generic;

// Private Arena defaults from retail build 25058153. All simulation time is
// expressed in host ticks. The world supplies its selected map's vortex centre.
public static class ArenaRules
{
    public const int Hz = 30;
    public const int RoundSeconds = 90;
    public const int WinsRequired = 3;
    public const int ElevatorSeconds = 10;
    public const int PickTemplateSeconds = 5;
    public const int PickSeconds = 20; // Actual private Arena runtime override in the stock recording.
    public const int PreRoundSeconds = 8;
    public const int RoundEndSeconds = 1;
    public const int PostRoundSeconds = 11;
    public const int FirstExposureSeconds = 1;
    public const int DamageIntervalSeconds = 1;
    public const int DamagePerTick = 15;
    public const float StartRadius = 38f;
    public const float FirstRadius = 8f;
    public const float SecondRadius = 5f;
    public const float FinalRadius = 0f;
    public const int FirstShrinkSeconds = 25;
    public const int FirstHoldSeconds = 20;
    public const int SecondShrinkSeconds = 13;
    public const int SecondHoldSeconds = 20;
    public const int LastShrinkSeconds = 13;

    public static float RadiusAt(int ageTicks)
    {
        if (ageTicks < 0) throw new ArgumentOutOfRangeException("ageTicks");
        int t = ageTicks;
        if (t < FirstShrinkSeconds * Hz) return Lerp(StartRadius, FirstRadius, t, FirstShrinkSeconds);
        t -= FirstShrinkSeconds * Hz;
        if (t < FirstHoldSeconds * Hz) return FirstRadius;
        t -= FirstHoldSeconds * Hz;
        if (t < SecondShrinkSeconds * Hz) return Lerp(FirstRadius, SecondRadius, t, SecondShrinkSeconds);
        t -= SecondShrinkSeconds * Hz;
        if (t < SecondHoldSeconds * Hz) return SecondRadius;
        t -= SecondHoldSeconds * Hz;
        if (t < LastShrinkSeconds * Hz) return Lerp(SecondRadius, FinalRadius, t, LastShrinkSeconds);
        return FinalRadius;
    }

    static float Lerp(float start, float end, int tick, int seconds)
    {
        return start + (end - start) * ((float)tick / (seconds * Hz));
    }
}

public enum ArenaMatchPhase
{
    Elevator, Picking, PreRound, Fighting, SuddenDeath, RoundEnding, PostRound, Finished
}

public interface IArenaRoundWorld
{
    void ResetRound(int round);
    bool IsAlive(int seat);
    float DistanceSquaredFromVortexCenter(int seat);
    void ApplyVortexDamage(int seat, int amount);
}

public sealed class ArenaRoundResult
{
    public readonly int Round;
    public readonly int WinningTeam; // 0 = draw, teams are 1 and 2.
    public readonly int CombatStartTick;
    public readonly int WipeTick;

    internal ArenaRoundResult(int round, int winningTeam, int combatStartTick, int wipeTick)
    {
        Round = round;
        WinningTeam = winningTeam;
        CombatStartTick = combatStartTick;
        WipeTick = wipeTick;
    }
}

public sealed class ArenaMatch
{
    readonly IArenaRoundWorld world;
    readonly int[] teams;
    readonly int[] nextDamage;
    readonly List<ArenaRoundResult> results = new List<ArenaRoundResult>();
    readonly IList<ArenaRoundResult> readOnlyResults;
    readonly int firstTick;
    int combatStart;
    int tick;
    int deadline = -1;
    int vortexStart;
    bool initialized;

    public ArenaMatch(int[] teamBySeat, int firstTick, IArenaRoundWorld world)
    {
        if (world == null) throw new ArgumentNullException("world");
        if (firstTick < 0) throw new ArgumentOutOfRangeException("firstTick");
        if (teamBySeat == null || (teamBySeat.Length != 2 && teamBySeat.Length != 4 && teamBySeat.Length != 6))
            throw new ArgumentException("Supply two, four or six seats.", "teamBySeat");
        int blue = 0;
        foreach (int team in teamBySeat)
        {
            if (team == 1) blue++;
            else if (team != 2) throw new ArgumentOutOfRangeException("teamBySeat");
        }
        if (blue * 2 != teamBySeat.Length)
            throw new ArgumentException("Arena requires equal team sizes.", "teamBySeat");
        this.teams = (int[])teamBySeat.Clone();
        this.world = world;
        this.firstTick = firstTick;
        this.tick = firstTick - 1;
        this.PhaseStartTick = firstTick;
        readOnlyResults = results.AsReadOnly();
        nextDamage = new int[teams.Length];
        Phase = ArenaMatchPhase.Elevator;
    }

    public ArenaMatchPhase Phase { get; private set; }
    public int Round { get; private set; }
    public int Team1Score { get; private set; }
    public int Team2Score { get; private set; }
    public int MatchWinner { get; private set; }
    public int LastTick { get { return tick; } }
    public int PhaseStartTick { get; private set; }
    public int TicksRemaining { get { return deadline < 0 ? 0 : Math.Max(0, deadline - tick); } }
    public float VortexRadius { get; private set; }
    public IList<ArenaRoundResult> Results { get { return readOnlyResults; } }

    void Enter(ArenaMatchPhase phase, int durationSeconds)
    {
        Phase = phase;
        PhaseStartTick = tick;
        deadline = durationSeconds < 0 ? -1 : checked(tick + durationSeconds * ArenaRules.Hz);
    }

    void NewRound(bool opening)
    {
        Round++;
        VortexRadius = 0;
        for (int i = 0; i < nextDamage.Length; ++i) nextDamage[i] = -1;
        world.ResetRound(Round);
        Enter(opening ? ArenaMatchPhase.Elevator : ArenaMatchPhase.Picking,
              opening ? ArenaRules.ElevatorSeconds : ArenaRules.PickSeconds);
    }

    void AtDeadline()
    {
        switch (Phase)
        {
            case ArenaMatchPhase.Elevator:
            case ArenaMatchPhase.PreRound:
                combatStart = tick;
                Enter(ArenaMatchPhase.Fighting, ArenaRules.RoundSeconds);
                break;
            case ArenaMatchPhase.Picking:
                Enter(ArenaMatchPhase.PreRound, ArenaRules.PreRoundSeconds);
                break;
            case ArenaMatchPhase.Fighting:
                vortexStart = tick;
                Enter(ArenaMatchPhase.SuddenDeath, -1);
                break;
            case ArenaMatchPhase.RoundEnding:
                Enter(ArenaMatchPhase.PostRound, ArenaRules.PostRoundSeconds);
                break;
            case ArenaMatchPhase.PostRound:
                if (MatchWinner != 0) Enter(ArenaMatchPhase.Finished, -1);
                else NewRound(false);
                break;
        }
    }

    void ApplyVortex()
    {
        VortexRadius = ArenaRules.RadiusAt(tick - vortexStart);
        float radiusSquared = VortexRadius * VortexRadius;
        int dueSeats = 0;
        for (int seat = 0; seat < teams.Length; ++seat)
        {
            if (!world.IsAlive(seat)) continue;
            float distance = world.DistanceSquaredFromVortexCenter(seat);
            if (distance < 0 || float.IsNaN(distance) || float.IsInfinity(distance))
                throw new InvalidOperationException("Invalid authoritative distance to vortex centre.");
            if (VortexRadius > 0 && distance <= radiusSquared)
            {
                nextDamage[seat] = -1;
                continue;
            }
            if (nextDamage[seat] < 0)
                nextDamage[seat] = tick + ArenaRules.FirstExposureSeconds * ArenaRules.Hz;
            if (tick == nextDamage[seat])
            {
                dueSeats |= 1 << seat;
                nextDamage[seat] += ArenaRules.DamageIntervalSeconds * ArenaRules.Hz;
            }
        }
        for (int seat = 0; seat < teams.Length; ++seat)
            if ((dueSeats & (1 << seat)) != 0) world.ApplyVortexDamage(seat, ArenaRules.DamagePerTick);
    }

    void SettleWipe()
    {
        int survivors = 0;
        for (int seat = 0; seat < teams.Length; ++seat)
            if (world.IsAlive(seat)) survivors |= teams[seat];
        if (survivors == 3) return;
        // No surviving team on the same authoritative tick: replay the round
        // without assigning a score to a team based on seat iteration order.
        int winner = survivors;
        results.Add(new ArenaRoundResult(Round, winner, combatStart, tick));
        if (winner == 1) Team1Score++;
        if (winner == 2) Team2Score++;
        if (Team1Score == ArenaRules.WinsRequired || Team2Score == ArenaRules.WinsRequired)
            MatchWinner = winner;
        Enter(ArenaMatchPhase.RoundEnding, ArenaRules.RoundEndSeconds);
    }

    // Call on the simulation thread with each consecutive host tick. A retry
    // of the most recent tick is harmless. Resolve all combat for this tick
    // inside the callback; simultaneous kills are adjudicated after it returns.
    public void Advance(int hostTick, Action<int> simulateCombat)
    {
        if (initialized && hostTick == tick) return;
        if ((!initialized && hostTick != firstTick) || (initialized && hostTick != tick + 1))
            throw new ArgumentException("Advance must receive consecutive host ticks.", "hostTick");
        tick = hostTick;
        if (!initialized)
        {
            NewRound(true);
            initialized = true;
        }
        else if (deadline >= 0 && tick == deadline) AtDeadline();
        if (Phase != ArenaMatchPhase.Fighting && Phase != ArenaMatchPhase.SuddenDeath) return;
        if (simulateCombat != null) simulateCombat(tick);
        if (Phase == ArenaMatchPhase.SuddenDeath) ApplyVortex();
        SettleWipe();
    }
}
